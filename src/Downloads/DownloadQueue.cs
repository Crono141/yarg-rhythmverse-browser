using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Downloads
{
    public enum DownloadState
    {
        Queued,
        Downloading,
        Installing,
        /// <summary>
        /// On disk; the game takes it from here (<see cref="DownloadQueue.Advance"/>): Finding Video, then Scanning, then
        /// In Library. Not finished yet: the song isn't playable until it's been scanned.
        /// </summary>
        Installed,
        /// <summary>chvideo is looking for the song's music video, before the song goes into the library.</summary>
        FindingVideo,
        /// <summary>Being scanned into YARG's library.</summary>
        Scanning,
        /// <summary>Scanned: playable (or rejected by YARG's scanner, which the row then says).</summary>
        InLibrary,
        /// <summary>Already in the songs folder; nothing was downloaded.</summary>
        AlreadyInstalled,
        /// <summary>Hosted somewhere other than its source (e.g. Google Drive): see <see cref="DownloadItem.ExternalUrl"/>.</summary>
        External,
        Failed,
        Cancelled,
    }

    public sealed class DownloadItem
    {
        public readonly SongFile Song;
        public DownloadState State { get; internal set; } = DownloadState.Queued;
        public long Bytes { get; internal set; }
        public long? Total { get; internal set; }
        /// <summary>Downloaded again on purpose (Download Again): installed over the copy already there.</summary>
        public bool Again { get; internal set; }

        /// <summary>Set when Installed or AlreadyInstalled.</summary>
        public string Folder { get; internal set; }
        public string ExternalUrl { get; internal set; }
        /// <summary>Why it failed, in words for the player.</summary>
        public string Error { get; internal set; }
        /// <summary>What happened about a music video: "Video added", or why not. Null when none was looked for.</summary>
        public string VideoNote { get; set; }
        /// <summary>When it was queued, and when it last finished (UTC).</summary>
        public DateTime QueuedAt { get; } = DateTime.UtcNow;
        public DateTime? FinishedAt { get; internal set; }
        public int Attempts { get; internal set; }

        internal CancellationTokenSource Cancel;

        internal DownloadItem(SongFile song) { Song = song; }

        /// <summary>0 to 1, or null when the size is unknown.</summary>
        public double? Progress => Total is long t && t > 0 ? Math.Min(1.0, (double) Bytes / t) : (double?) null;

        public bool IsFinished => State is DownloadState.InLibrary or DownloadState.AlreadyInstalled or DownloadState.External
            or DownloadState.Failed or DownloadState.Cancelled;
    }

    /// <summary>
    /// Downloads and installs the songs the player picks, two at a time (the handoff's limit, polite to any source). Each
    /// item goes Queued → Downloading → Installing → Installed, or ends AlreadyInstalled, External, Failed or
    /// Cancelled. A network failure is retried twice from the start (the server can't resume a download); a failed or
    /// cancelled item can be retried by hand. <see cref="Changed"/> fires on worker threads: the game must switch to
    /// Unity's main thread before touching any UI.
    /// </summary>
    public sealed class DownloadQueue : IDisposable
    {
        public const int MaxParallel = 2;
        private const int AutoRetries = 2;

        private readonly IDownloader _downloader;
        private readonly Installer _installer;
        private readonly InstalledIndex _index;
        private readonly string _workFolder;
        private readonly SemaphoreSlim _slots = new SemaphoreSlim(MaxParallel, MaxParallel);
        private readonly List<DownloadItem> _items = new List<DownloadItem>();
        private readonly object _lock = new object();

        /// <summary>An item changed state or made progress (raised at most every 100 ms per item while downloading).</summary>
        public event Action<DownloadItem> Changed;

        /// <param name="workFolder">
        /// Where files are downloaded before installing. Keep it outside YARG's song folders: a scan that ran into a
        /// half-finished or leftover download would list that song twice. Leftovers from a previous run are deleted here.
        /// </param>
        public DownloadQueue(IDownloader downloader, Installer installer, InstalledIndex index, string workFolder)
        {
            _downloader = downloader;
            _installer = installer;
            _index = index;
            _workFolder = workFolder;
            RemoveLeftovers();
        }

        /// <summary>Downloads and staging folders left behind by a crash or a forced quit.</summary>
        private void RemoveLeftovers()
        {
            try
            {
                if (Directory.Exists(_workFolder))
                    foreach (var file in Directory.GetFiles(_workFolder))
                        if (file.EndsWith(".download", StringComparison.Ordinal) || file.EndsWith(".part", StringComparison.Ordinal))
                            TryDelete(file);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            _installer.RemoveLeftovers();
        }

        public IReadOnlyList<DownloadItem> Items { get { lock (_lock) return _items.ToList(); } }

        /// <summary>The queued or running item for this file, if any.</summary>
        public DownloadItem Find(SongFile song)
        {
            lock (_lock) return _items.LastOrDefault(i => i.Song.Key == song.Key);
        }

        /// <summary>
        /// Adds a song; returns its item. A song already queued or downloading isn't added twice. With
        /// <paramref name="again"/>, a song already installed is downloaded and installed over its copy anyway (Download
        /// Again: Crono141 had a download YARG couldn't play and no way to fetch it again).
        /// </summary>
        public DownloadItem Enqueue(SongFile song, bool again = false)
        {
            DownloadItem item;
            lock (_lock)
            {
                var existing = _items.LastOrDefault(i => i.Song.Key == song.Key);
                if (existing != null && !existing.IsFinished) return existing;
                item = new DownloadItem(song) { Again = again };
                _items.Add(item);
            }
            Start(item);
            return item;
        }

        public void Cancel(DownloadItem item)
        {
            if (item.IsFinished) return;
            item.Cancel?.Cancel();
        }

        /// <summary>Tries a failed or cancelled item again.</summary>
        public void Retry(DownloadItem item)
        {
            if (item.State != DownloadState.Failed && item.State != DownloadState.Cancelled) return;
            item.Error = null;
            item.Bytes = 0;
            item.Total = null;
            Set(item, DownloadState.Queued);
            Start(item);
        }

        /// <summary>Finished items are dropped from <see cref="Items"/>.</summary>
        public void ClearFinished()
        {
            lock (_lock) _items.RemoveAll(i => i.IsFinished);
        }

        private void Start(DownloadItem item)
        {
            item.Cancel = new CancellationTokenSource();
            Raise(item);
            _ = Task.Run(() => RunAsync(item, item.Cancel.Token));
        }

        private async Task RunAsync(DownloadItem item, CancellationToken cancel)
        {
            var installed = _index.Find(item.Song);
            if (installed != null && !item.Again && !installed.IsOutdated(item.Song)) // an outdated copy is downloaded again and replaced
            {
                item.Folder = installed.Folder;
                Set(item, DownloadState.AlreadyInstalled);
                return;
            }
            // Charts on Google Drive or Dropbox download like any other (the source's downloader handles them); other
            // external links are for the web browser.
            if (item.Song.IsExternal && !Sources.FileHosts.HostLink.Parse(item.Song.ExternalUrl).Downloadable)
            {
                item.ExternalUrl = item.Song.ExternalUrl;
                Set(item, DownloadState.External);
                return;
            }

            string file = Path.Combine(_workFolder, SongFolderName.Clean(item.Song.Source + "-" + item.Song.FileId) + ".download");
            try
            {
                await _slots.WaitAsync(cancel).ConfigureAwait(false);
                try
                {
                    Directory.CreateDirectory(_workFolder);
                    await DownloadWithRetriesAsync(item, file, cancel).ConfigureAwait(false);

                    Set(item, DownloadState.Installing);
                    var result = await Task.Run(() => _installer.Install(file, item.Song, cancel), cancel).ConfigureAwait(false);
                    var record = InstallRecord.Read(result.Folder);
                    if (record != null) _index.Add(result.Folder, record);
                    item.Folder = result.Folder;
                    // Clean up before saying Installed: whoever listens may move on (or quit) at once.
                    TryDelete(file);
                    Set(item, DownloadState.Installed);
                }
                finally
                {
                    _slots.Release();
                }
            }
            catch (OperationCanceledException)
            {
                Set(item, DownloadState.Cancelled);
            }
            catch (ExternalFileException e)
            {
                item.ExternalUrl = e.Url;
                Set(item, DownloadState.External);
            }
            catch (Exception e) when (e is IOException || e is InstallException || e is System.Net.Http.HttpRequestException ||
                                      e is UnauthorizedAccessException || e is InvalidOperationException)
            {
                item.Error = e.Message;
                Set(item, DownloadState.Failed);
            }
            catch (ObjectDisposedException) when (item.State == DownloadState.Installed)
            {
                // The queue was disposed as the finished download handed back its slot (the listener moved on at once):
                // the song is installed, and stays so.
            }
            catch (Exception e)
            {
                // Anything unexpected still ends the item, so it never sits in "Queued" or "Downloading" forever.
                item.Error = $"Unexpected error: {e.GetType().Name}: {e.Message}";
                Set(item, DownloadState.Failed);
            }
            finally
            {
                TryDelete(file);
                TryDelete(file + ".part");
            }
        }

        private async Task DownloadWithRetriesAsync(DownloadItem item, string file, CancellationToken cancel)
        {
            for (int attempt = 0; ; attempt++)
            {
                item.Attempts++;
                item.Bytes = 0;
                Set(item, DownloadState.Downloading);
                var progress = new InlineProgress(p =>
                {
                    item.Bytes = p.Bytes;
                    item.Total = p.Total ?? item.Song.SizeBytes;
                    Raise(item);
                });
                try
                {
                    await _downloader.DownloadAsync(item.Song, file, progress, cancel).ConfigureAwait(false);
                    return;
                }
                catch (Exception e) when (attempt < AutoRetries && !cancel.IsCancellationRequested &&
                                          (e is IOException || e is System.Net.Http.HttpRequestException))
                {
                    await Task.Delay(TimeSpan.FromSeconds(2 * (attempt + 1)), cancel).ConfigureAwait(false);
                }
            }
        }

        private void Set(DownloadItem item, DownloadState state)
        {
            item.State = state;
            if (item.IsFinished) item.FinishedAt = DateTime.UtcNow;
            Raise(item);
        }

        /// <summary>
        /// Moves an installed item through the game's own steps: <see cref="DownloadState.FindingVideo"/>,
        /// <see cref="DownloadState.Scanning"/>, <see cref="DownloadState.InLibrary"/>. Raises <see cref="Changed"/>.
        /// </summary>
        public void Advance(DownloadItem item, DownloadState state)
        {
            if (state != DownloadState.FindingVideo && state != DownloadState.Scanning && state != DownloadState.InLibrary)
                throw new ArgumentOutOfRangeException(nameof(state), state, "only the steps after installing");
            Set(item, state);
        }

        private void Raise(DownloadItem item)
        {
            try { Changed?.Invoke(item); }
            catch { /* a listener's bug must not break a download */ }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        public void Dispose()
        {
            foreach (var item in Items) item.Cancel?.Cancel();
            _slots.Dispose();
        }

        /// <summary>Progress&lt;T&gt; posts to a captured context; this calls straight through on the worker thread.</summary>
        private sealed class InlineProgress : IProgress<(long Bytes, long? Total)>
        {
            private readonly Action<(long Bytes, long? Total)> _report;
            public InlineProgress(Action<(long Bytes, long? Total)> report) { _report = report; }
            public void Report((long Bytes, long? Total) value) => _report(value);
        }
    }
}
