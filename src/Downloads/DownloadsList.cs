using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Downloads
{
    /// <summary>A download that failed or was cancelled, kept so it can be retried after YARG restarts.</summary>
    public sealed class FailedDownload
    {
        [JsonProperty("song")] public SongFile Song = new SongFile();
        [JsonProperty("state")] public DownloadState State = DownloadState.Failed;
        [JsonProperty("error")] public string Error = "";
        [JsonProperty("at")] public DateTime At;
    }

    /// <summary>
    /// The failed and cancelled downloads, saved between sessions (<c>download-history.json</c> in the plugin's cache).
    /// Successful ones need no list: each has its <c>song-browser.json</c> in the download folder. A song that later
    /// downloads drops off this list. Only the newest <see cref="Limit"/> are kept.
    /// </summary>
    public sealed class DownloadHistory
    {
        public const int Limit = 200;

        private readonly string _path;
        private readonly object _lock = new object();
        private List<FailedDownload> _failed = new List<FailedDownload>();

        public DownloadHistory(string path)
        {
            _path = path;
            try
            {
                if (File.Exists(path)) _failed = JsonConvert.DeserializeObject<List<FailedDownload>>(File.ReadAllText(path)) ?? _failed;
                _failed.RemoveAll(f => f?.Song == null || f.Song.FileId.Length == 0);
            }
            catch (Exception e) when (e is IOException || e is JsonException || e is UnauthorizedAccessException)
            {
                _failed = new List<FailedDownload>();
            }
        }

        /// <summary>Newest first.</summary>
        public IReadOnlyList<FailedDownload> Failed { get { lock (_lock) return _failed.OrderByDescending(f => f.At).ToList(); } }

        /// <summary>Notes where a download ended: kept if it failed or was cancelled, forgotten once it's downloaded.</summary>
        public void Record(DownloadItem item)
        {
            if (item == null) return;
            lock (_lock)
            {
                switch (item.State)
                {
                    case DownloadState.Failed:
                    case DownloadState.Cancelled:
                        _failed.RemoveAll(f => f.Song.Key == item.Song.Key);
                        _failed.Add(new FailedDownload
                        {
                            Song = item.Song,
                            State = item.State,
                            Error = item.Error ?? "",
                            At = item.FinishedAt ?? DateTime.UtcNow,
                        });
                        if (_failed.Count > Limit) _failed = _failed.OrderByDescending(f => f.At).Take(Limit).ToList();
                        break;
                    case DownloadState.Installed:
                    case DownloadState.InLibrary:
                    case DownloadState.AlreadyInstalled:
                        if (_failed.RemoveAll(f => f.Song.Key == item.Song.Key) == 0) return;
                        break;
                    default:
                        return;
                }
            }
            Save();
        }

        public void Forget(string key)
        {
            lock (_lock)
            {
                if (_failed.RemoveAll(f => f.Song.Key == key) == 0) return;
            }
            Save();
        }

        public void Clear()
        {
            lock (_lock) _failed.Clear();
            Save();
        }

        private void Save()
        {
            try
            {
                string json;
                lock (_lock) json = JsonConvert.SerializeObject(_failed, Formatting.Indented);
                Directory.CreateDirectory(Path.GetDirectoryName(_path) ?? ".");
                File.WriteAllText(_path, json);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // Not saved: the list still holds them for this session.
            }
        }
    }

    public enum DownloadsSection
    {
        InProgress,
        Failed,
        Downloaded,
    }

    /// <summary>One row of the Downloads screen: a song with whatever is known about its download.</summary>
    public sealed class DownloadEntry
    {
        public DownloadsSection Section;
        public SongFile Song;
        /// <summary>This session's queue item, if the song was queued since YARG started.</summary>
        public DownloadItem Item;
        /// <summary>The installed copy in the download folder, if any.</summary>
        public InstalledSong Installed;
        /// <summary>The saved failure, for one from an earlier session.</summary>
        public FailedDownload Failure;
        /// <summary>When it was downloaded, or failed (UTC).</summary>
        public DateTime? At;

        public string Key => Song.Key;
        public string Folder => Item?.Folder ?? Installed?.Folder;
        public DownloadState? State => Item?.State ?? Failure?.State;
        public string Error => Item?.Error ?? Failure?.Error;
    }

    /// <summary>The Downloads screen's rows and their wording, without Unity.</summary>
    public static class DownloadsList
    {
        public static string SectionTitle(DownloadsSection section) => section switch
        {
            DownloadsSection.InProgress => "In Progress",
            DownloadsSection.Failed => "Failed or Cancelled",
            _ => "Downloaded",
        };

        /// <summary>
        /// In Progress (this session's unfinished items, in queue order), then Failed or Cancelled (this session's and the
        /// saved ones, newest first, leaving out any since downloaded), then Downloaded (every song in the download folder,
        /// newest first).
        /// </summary>
        public static List<DownloadEntry> Build(IEnumerable<DownloadItem> items, IEnumerable<InstalledSong> installed,
            IEnumerable<FailedDownload> saved)
        {
            var sessionItems = items.ToList();
            var installedList = installed.ToList();
            var installedKeys = new HashSet<string>(installedList.Select(i => i.Record.Key), StringComparer.Ordinal);
            var rows = new List<DownloadEntry>();

            var active = sessionItems.Where(i => !i.IsFinished).ToList();
            var activeKeys = new HashSet<string>(active.Select(i => i.Song.Key), StringComparer.Ordinal);
            rows.AddRange(active.Select(i => new DownloadEntry
            {
                Section = DownloadsSection.InProgress,
                Song = i.Song,
                Item = i,
                At = i.QueuedAt,
            }));

            // The latest item per song: a song retried in this session shows once.
            var latest = sessionItems
                .GroupBy(i => i.Song.Key)
                .Select(g => g.Last())
                .ToDictionary(i => i.Song.Key, StringComparer.Ordinal);

            var failed = latest.Values
                .Where(i => i.State is DownloadState.Failed or DownloadState.Cancelled or DownloadState.External)
                .Where(i => !installedKeys.Contains(i.Song.Key))
                .Select(i => new DownloadEntry
                {
                    Section = DownloadsSection.Failed,
                    Song = i.Song,
                    Item = i,
                    At = i.FinishedAt ?? i.QueuedAt,
                })
                .ToList();
            var failedKeys = new HashSet<string>(failed.Select(f => f.Key), StringComparer.Ordinal);
            failed.AddRange(saved
                .Where(f => !failedKeys.Contains(f.Song.Key) && !activeKeys.Contains(f.Song.Key) && !installedKeys.Contains(f.Song.Key))
                .Where(f => !latest.ContainsKey(f.Song.Key))
                .Select(f => new DownloadEntry { Section = DownloadsSection.Failed, Song = f.Song, Failure = f, At = f.At }));
            rows.AddRange(failed.OrderByDescending(f => f.At));

            rows.AddRange(installedList
                .Where(i => !activeKeys.Contains(i.Record.Key))
                .Select(i =>
                {
                    latest.TryGetValue(i.Record.Key, out var item);
                    return new DownloadEntry
                    {
                        Section = DownloadsSection.Downloaded,
                        // This session's song has everything the store said; an older download has its record.
                        Song = item?.Song ?? i.Record.ToSongFile(),
                        Item = item,
                        Installed = i,
                        At = i.Record.DownloadedAtUtc ?? item?.FinishedAt,
                    };
                })
                .OrderByDescending(e => e.At ?? DateTime.MinValue));
            return rows;
        }

        /// <summary>The row's status, short.</summary>
        public static string Status(DownloadEntry entry, bool cantPlay)
        {
            var item = entry.Item;
            switch (entry.State)
            {
                case DownloadState.Queued: return "Queued";
                case DownloadState.Downloading:
                    return item?.Progress is double p ? $"Downloading {(int) (p * 100)}%" : "Downloading";
                case DownloadState.Installing:
                case DownloadState.Installed:
                case DownloadState.Scanning:
                    return "Processing";
                case DownloadState.FindingVideo: return "Finding Video";
                case DownloadState.Failed: return "Failed";
                case DownloadState.Cancelled: return "Cancelled";
                case DownloadState.External: return "Hosted Elsewhere";
            }
            return cantPlay ? "Can't Play" : "In Library";
        }

        /// <summary>Whether the row is good news, bad news, or still going: for its color.</summary>
        public static int Tone(DownloadEntry entry, bool cantPlay) => entry.State switch
        {
            DownloadState.Failed => -1,
            DownloadState.Cancelled => -1,
            DownloadState.External => 0,
            DownloadState.Queued or DownloadState.Downloading or DownloadState.Installing or DownloadState.Installed
                or DownloadState.Scanning or DownloadState.FindingVideo => 0,
            _ => cantPlay ? -1 : 1,
        };

        /// <summary>
        /// Whether the downloaded song has a video YARG will play: a video file in its folder (an unpacked chart's, or one
        /// beside a CON), or a .sng downloaded with the video inside.
        /// </summary>
        public static bool HasVideo(DownloadEntry entry)
        {
            string folder = entry.Folder;
            if (entry.Installed?.Record.BundledVideo == true) return true;
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return false;
            return Directory.EnumerateFiles(folder).Any(IsVideoFile) ||
                   Directory.EnumerateDirectories(folder).Any(d => Directory.EnumerateFiles(d).Any(SongVideos.IsVideoFile));
        }

        private static readonly string[] VideoExtensions = { ".mp4", ".mov", ".webm", ".mkv" };

        private static bool IsVideoFile(string path) =>
            VideoExtensions.Any(e => string.Equals(e, Path.GetExtension(path), StringComparison.OrdinalIgnoreCase));
    }
}
