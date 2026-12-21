using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using YargSongBrowser.Browse;
using YargSongBrowser.Downloads;
using YargSongBrowser.Sources;
using YargSongBrowser.Sources.Encore;
using YargSongBrowser.Sources.Rhythmverse;

namespace YargSongBrowser.Game
{
    /// <summary>
    /// What the Song Browser page works with, kept for the whole session so results and downloads survive leaving
    /// the page: the song sources, the current results, and the download queue and installed index for the download
    /// folder. No Unity here; the page reads it on the main thread, and the queue's workers report through
    /// <see cref="TakeFinished"/>.
    /// </summary>
    internal sealed class BrowserServices
    {
        private static BrowserServices _instance;
        public static BrowserServices Instance => _instance ??= new BrowserServices();
        /// <summary>Null until the Song Browser page first needs it.</summary>
        public static BrowserServices Existing => _instance;

        /// <summary>Every store, in the order they're listed and searched: Rhythmverse, then Chorus Encore.</summary>
        public readonly SourceRegistry Sources;
        /// <summary>What the page lists: the browsed store, or a section per store for a search.</summary>
        public readonly StoreResults Results = new StoreResults();

        /// <summary>The store the player browses (More Options), Rhythmverse if the setting names none.</summary>
        public ISongSource BrowseStore => Sources.Get(Plugin.BrowseStore.Value) ?? Sources.All[0];
        /// <summary>30-second previews (Deezer), sharing the response cache.</summary>
        public readonly Previews.DeezerPreviews Previews;

        public DownloadQueue Queue { get; private set; }
        public InstalledIndex Index { get; private set; }
        /// <summary>The download folder the queue and index belong to.</summary>
        public string Root { get; private set; }

        private readonly ConcurrentQueue<DownloadItem> _finished = new ConcurrentQueue<DownloadItem>();

        /// <summary>The player's YARG library, for marking and hiding songs they already have. Empty until first read.</summary>
        public LibraryIndex Library { get; private set; } = LibraryIndex.Empty;
        private object _librarySongs;
        private bool _readingLibrary;

        /// <summary>
        /// Re-reads YARG's library if it changed since last time (a rescan makes a new song list): the names are taken
        /// on the main thread, the index built on the thread pool. Returns true when a new index is ready.
        /// </summary>
        public async Task<bool> RefreshLibraryAsync()
        {
            if (_readingLibrary) return false;
            object songs;
            try { songs = YargProbe.LibrarySongs(); }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Can't read YARG's library, so songs you have aren't marked: {e.Message}");
                _readingLibrary = true; // don't try again this session
                return false;
            }
            if (songs == null || ReferenceEquals(songs, _librarySongs)) return false;

            _readingLibrary = true;
            try
            {
                var names = YargProbe.LibraryNames(songs);
                var index = await Task.Run(() => LibraryIndex.Build(names));
                Library = index;
                _librarySongs = songs;
                Plugin.Log.LogInfo($"Library read for marking songs you have: {index.Count} songs.");
                return true;
            }
            finally
            {
                _readingLibrary = false;
            }
        }
        private Task _opening;

        // The external-processing hook, probed once per session: null when RbCon2Yarg.dll
        // is not next to the plugin (CONs are then stored as they are - docs/LIBRARY.md).
        private RbCon2YargConverter _conConverter;
        private bool _conConverterProbed;

        /// <summary>The Library screen's choices: hidden and removed songs, the videos turned down, earlier download folders.</summary>
        public Manage.LibraryChoices Choices => DownloadLibrary.Choices;

        /// <summary>Failed and cancelled downloads, kept between sessions for the Downloads screen and retrying.</summary>
        public DownloadHistory History { get; } =
            new DownloadHistory(Path.Combine(BepInEx.Paths.CachePath, "YargSongBrowser", "download-history.json"));

        private VideoFinder _videoFinder;
        private string _videoFinderFor;

        /// <summary>
        /// chvideo, for adding music videos to downloads; null if it isn't installed. Looked for again when the
        /// ChvideoPath setting changes. Inside a Flatpak sandbox the host's PATH can't be searched, so the host is
        /// asked to run "chvideo" by name if it isn't found in the home folder.
        /// </summary>
        public VideoFinder Videos
        {
            get
            {
                string setting = Plugin.ChvideoPath.Value ?? "";
                _toolsInstalled ??= Tools.IsInstalled;
                string key = setting + "|" + _toolsInstalled;
                if (_videoFinderFor == key) return _videoFinder;
                _videoFinderFor = key;

                bool windows = Path.DirectorySeparatorChar == '\\';
                bool flatpak = !windows && File.Exists("/.flatpak-info");
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string path = Environment.GetEnvironmentVariable("PATH");

                // The tools the plugin set up come next after a chvideo the player named; they run in the sandbox too.
                if (string.IsNullOrWhiteSpace(setting) && _toolsInstalled == true)
                {
                    string ownCache = Path.Combine(BepInEx.Paths.CachePath, "YargSongBrowser");
                    bool conVideos = Plugin.Hooks == null || Plugin.Hooks.IsFeatureAvailable(HookTargets.ConVideos);
                    string ownFfmpeg = Tools.BundledFfmpeg ?? Chvideo.Find("", path, home, windows, File.Exists, "ffmpeg") ?? "ffmpeg";
                    _videoFinder = new VideoFinder(Tools.ChvideoPath, Path.Combine(ownCache, "video-logs"), false,
                        conVideos ? new YargConFiles() : null, Path.Combine(ownCache, "video-work"), ownFfmpeg,
                        Tools.RunEnvironment(path), Tools);
                    Plugin.Log.LogInfo($"chvideo: {Tools.ChvideoPath} (set up by the Song Browser in {Tools.Root})");
                    return _videoFinder;
                }

                string exe = Chvideo.Find(setting, path, home, windows, File.Exists);
                if (exe == null && flatpak && string.IsNullOrWhiteSpace(setting)) exe = Chvideo.Name;

                // CON songs' audio is unpacked under BepInEx's cache, inside YARG's folder, which the host also sees
                // when chvideo runs outside a Flatpak sandbox.
                string cache = Path.Combine(BepInEx.Paths.CachePath, "YargSongBrowser");
                bool cons = Plugin.Hooks == null || Plugin.Hooks.IsFeatureAvailable(HookTargets.ConVideos);
                // FFmpeg mixes a CON song's audio down for chvideo, which needs FFmpeg on the PATH itself.
                string ffmpeg = Chvideo.Find("", Environment.GetEnvironmentVariable("PATH"), home, windows, File.Exists, "ffmpeg") ?? "ffmpeg";
                _videoFinder = exe == null
                    ? null
                    : new VideoFinder(exe, Path.Combine(cache, "video-logs"), flatpak,
                        cons ? new YargConFiles() : null, Path.Combine(cache, "video-work"), ffmpeg);
                Plugin.Log.LogInfo(exe == null
                    ? "chvideo not found: downloads won't get music videos (docs/VIDEOS.md)."
                    : $"chvideo: {exe}{(flatpak ? " (run on the host through flatpak-spawn)" : "")}");
                return _videoFinder;
            }
        }

        private bool? _toolsInstalled;
        private VideoTools _tools;

        /// <summary>
        /// The music video tools the plugin sets up when the player agrees (docs/VIDEOS.md, "Setting up the tools"), in
        /// the shared plugin data folder, which YARG updates don't touch.
        /// </summary>
        public VideoTools Tools
        {
            get
            {
                if (_tools != null) return _tools;
                bool windows = Path.DirectorySeparatorChar == '\\';
                string data = windows
                    ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
                    : Environment.GetEnvironmentVariable("XDG_DATA_HOME") is string xdg && xdg.Length > 0
                        ? xdg
                        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
                _tools = new VideoTools(Path.Combine(data, "YargPlugins", "tools", "video"), windows,
                    System.Runtime.InteropServices.RuntimeInformation.OSArchitecture, Http)
                {
                    AutoUpdate = () => Plugin.UpdateVideoTools.Value,
                    Log = line => Plugin.Log.LogInfo(line),
                };
                return _tools;
            }
        }

        /// <summary>The tools were set up or removed: chvideo is looked for again.</summary>
        public void VideoToolsChanged()
        {
            _toolsInstalled = null;
            _videoFinderFor = null;
        }

        private static System.Net.Http.HttpClient _http;
        private static System.Net.Http.HttpClient Http => _http ??= new System.Net.Http.HttpClient { Timeout = TimeSpan.FromMinutes(30) };

        public static VideoSettings VideoSettings() => new VideoSettings
        {
            AllowFanUploads = Plugin.VideoFanUploads.Value,
            MinHeight = Math.Max(0, Plugin.VideoMinHeight.Value),
        };

        /// <summary>Downloads in progress go here, outside every song folder (docs/LIBRARY.md).</summary>
        public static string WorkFolder => Path.Combine(Path.GetTempPath(), "YargSongBrowser-downloads");

        private BrowserServices()
        {
            var cache = new ResponseCache(Path.Combine(BepInEx.Paths.CachePath, "YargSongBrowser"));
            var rhythmverse = new RhythmverseSource(cache);
            var encore = new EncoreSource(cache, wantVideo: () => Plugin.VideoBackgrounds.Value);
            Previews = new Previews.DeezerPreviews(cache);
            Sources = new SourceRegistry(rhythmverse, encore);
        }

        /// <summary>Downloads queued, running or installing.</summary>
        public bool DownloadsRunning => Queue != null && Queue.Items.Any(i => !i.IsFinished);

        /// <summary>
        /// Makes <paramref name="root"/> the folder the queue installs into and the index reads, unless downloads are
        /// still running into the current one. Reading the folder happens off the main thread.
        /// </summary>
        public Task OpenFolderAsync(string root)
        {
            if (Queue != null && root == Root) return Task.CompletedTask;
            if (_opening != null && !_opening.IsCompleted) return _opening;
            if (DownloadsRunning) return Task.CompletedTask;
            return _opening = OpenAsync(root);
        }

        private async Task OpenAsync(string root)
        {
            var (queue, index) = await Task.Run(() =>
            {
                var idx = new InstalledIndex(root);
                var installer = new Installer(root, EnsureConverter(), msg => Plugin.Log.LogInfo(msg),
                    bundledVideo: _ => Plugin.VideoBackgrounds.Value);
                return (new DownloadQueue(Sources, installer, idx, WorkFolder), idx);
            });
            var old = Queue;
            queue.Changed += OnChanged;
            Queue = queue;
            Index = index;
            Root = root;
            if (old != null)
            {
                old.Changed -= OnChanged;
                old.Dispose();
            }
            Plugin.Log.LogInfo($"Download folder opened: {root} ({index.Count} songs downloaded there before).");
        }

        /// <summary>Probes for the colocated external-processing library once per session.</summary>
        private RbCon2YargConverter EnsureConverter()
        {
            if (!_conConverterProbed)
            {
                _conConverterProbed = true;
                _conConverter = RbCon2YargConverter.TryLoad(msg => Plugin.Log.LogInfo(msg));
            }
            return _conConverter;
        }

        /// <summary>Raised on the queue's worker threads.</summary>
        private void OnChanged(DownloadItem item)
        {
            // Installed isn't finished: the game still finds its video and scans it, starting from here.
            if (item.State == DownloadState.Installed || item.IsFinished) _finished.Enqueue(item);
        }

        /// <summary>Items that finished since the last call, for toasts. Main thread.</summary>
        public bool TakeFinished(out DownloadItem item) => _finished.TryDequeue(out item);
    }
}
