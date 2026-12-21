using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using YargSongBrowser.Downloads;

namespace YargSongBrowser.Manage
{
    /// <summary>A song the player hid from YARG's library. Its files stay where they are.</summary>
    public sealed class HiddenSong
    {
        [JsonProperty("hash")] public string Hash = "";
        [JsonProperty("artist")] public string Artist = "";
        [JsonProperty("title")] public string Title = "";
        [JsonProperty("charter")] public string Charter = "";
        [JsonProperty("location")] public string Location = "";
        [JsonProperty("kind")] public SongKind Kind;
        [JsonProperty("sub_name")] public string SubName = "";
        [JsonProperty("at")] public DateTime At;

        /// <summary>The song as the Library screen works with it (YARG leaves it out of its own list while hidden).</summary>
        public LibrarySong ToSong() => new LibrarySong
        {
            Hash = Hash, Artist = Artist, Title = Title, Charter = Charter, Location = Location, Kind = Kind, SubName = SubName ?? "",
        };
    }

    /// <summary>A file or folder moved out of the library, and where it came from.</summary>
    public sealed class MovedPath
    {
        [JsonProperty("from")] public string From = "";
        [JsonProperty("to")] public string To = "";
    }

    /// <summary>A song (or a CON pack of songs) the player removed: moved to the Removed Songs folder, restorable.</summary>
    public sealed class RemovedSong
    {
        [JsonProperty("id")] public string Id = "";
        [JsonProperty("artist")] public string Artist = "";
        [JsonProperty("title")] public string Title = "";
        [JsonProperty("charter")] public string Charter = "";
        [JsonProperty("kind")] public SongKind Kind;
        /// <summary>The song's files: the chart folder, .sng or CON first, then any videos beside a CON.</summary>
        [JsonProperty("moved")] public List<MovedPath> Moved = new List<MovedPath>();
        /// <summary>For a CON pack: every song that was in it.</summary>
        [JsonProperty("songs")] public List<string> Songs = new List<string>();
        [JsonProperty("at")] public DateTime At;

        [JsonIgnore] public string OriginalPath => Moved.Count > 0 ? Moved[0].From : "";
        [JsonIgnore] public string StoredPath => Moved.Count > 0 ? Moved[0].To : "";
        [JsonIgnore] public string Display => Artist.Length > 0 ? Artist + " - " + Title : Title;
    }

    /// <summary>The videos chvideo gave a song: the one it has now, and those the player turned down.</summary>
    public sealed class VideoChoice
    {
        /// <summary>The video the song has (its link), if the plugin found it; empty if unknown.</summary>
        [JsonProperty("used")] public string Used = "";
        /// <summary>Videos the player deleted: Find Different Video asks chvideo to leave them out.</summary>
        [JsonProperty("rejected")] public List<string> Rejected = new List<string>();
    }

    /// <summary>
    /// What the player chose on the Library screen, kept between sessions (<c>library.json</c> in the plugin's config
    /// folder): hidden songs, removed songs, the videos turned down per song, and earlier download folders. Thread-safe;
    /// every change is saved at once.
    /// </summary>
    public sealed class LibraryChoices
    {
        private sealed class Data
        {
            [JsonProperty("hidden")] public List<HiddenSong> Hidden = new List<HiddenSong>();
            [JsonProperty("removed")] public List<RemovedSong> Removed = new List<RemovedSong>();
            [JsonProperty("videos")] public Dictionary<string, VideoChoice> Videos = new Dictionary<string, VideoChoice>(StringComparer.Ordinal);
            [JsonProperty("earlier_download_folders")] public List<string> EarlierDownloadFolders = new List<string>();
            [JsonProperty("moved_away")] public Dictionary<string, DateTime> MovedAway = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        }

        private readonly string _path;
        private readonly object _lock = new object();
        private Data _data = new Data();

        /// <summary>Bumped by every change, so a screen can tell when to redraw.</summary>
        public int Version { get; private set; }

        public LibraryChoices(string path)
        {
            _path = path;
            try
            {
                if (path != null && File.Exists(path)) _data = JsonConvert.DeserializeObject<Data>(File.ReadAllText(path)) ?? _data;
            }
            catch (Exception e) when (e is IOException || e is JsonException || e is UnauthorizedAccessException)
            {
                // A broken file: start empty rather than fail. The old one is kept beside it.
                try { File.Copy(path, path + ".broken", overwrite: true); } catch (Exception) { /* nothing more to do */ }
                _data = new Data();
            }
            _data.Hidden ??= new List<HiddenSong>();
            _data.Removed ??= new List<RemovedSong>();
            _data.Videos ??= new Dictionary<string, VideoChoice>(StringComparer.Ordinal);
            _data.EarlierDownloadFolders ??= new List<string>();
            _data.MovedAway ??= new Dictionary<string, DateTime>(StringComparer.Ordinal);
            _data.Hidden.RemoveAll(h => h == null || string.IsNullOrEmpty(h.Hash));
            _data.Removed.RemoveAll(r => r == null || r.Moved == null || r.Moved.Count == 0);
        }

        // ------------------------------------------------------------ hidden

        public IReadOnlyList<HiddenSong> Hidden { get { lock (_lock) return _data.Hidden.OrderByDescending(h => h.At).ToList(); } }

        /// <summary>The hashes to leave out of YARG's library.</summary>
        public HashSet<string> HiddenHashes()
        {
            lock (_lock) return new HashSet<string>(_data.Hidden.Select(h => h.Hash), StringComparer.OrdinalIgnoreCase);
        }

        public bool IsHidden(string hash)
        {
            lock (_lock) return _data.Hidden.Any(h => string.Equals(h.Hash, hash, StringComparison.OrdinalIgnoreCase));
        }

        public void Hide(LibrarySong song, DateTime now)
        {
            lock (_lock)
            {
                if (_data.Hidden.Any(h => string.Equals(h.Hash, song.Hash, StringComparison.OrdinalIgnoreCase))) return;
                _data.Hidden.Add(new HiddenSong
                {
                    Hash = song.Hash,
                    Artist = song.Artist,
                    Title = song.Title,
                    Charter = song.Charter,
                    Location = song.Location,
                    Kind = song.Kind,
                    SubName = song.SubName,
                    At = now,
                });
            }
            Save();
        }

        public void Unhide(string hash)
        {
            lock (_lock)
            {
                if (_data.Hidden.RemoveAll(h => string.Equals(h.Hash, hash, StringComparison.OrdinalIgnoreCase)) == 0) return;
            }
            Save();
        }

        // ------------------------------------------------------------ removed

        public IReadOnlyList<RemovedSong> Removed { get { lock (_lock) return _data.Removed.OrderByDescending(r => r.At).ToList(); } }

        /// <summary>The places songs were removed from, for leaving them out of YARG's library until its next rescan.</summary>
        public List<string> RemovedPlaces()
        {
            lock (_lock) return _data.Removed.SelectMany(r => r.Moved).Select(m => m.From).ToList();
        }

        public void AddRemoved(RemovedSong removed)
        {
            lock (_lock) _data.Removed.Add(removed);
            Save();
        }

        public void ForgetRemoved(string id)
        {
            lock (_lock)
            {
                if (_data.Removed.RemoveAll(r => r.Id == id) == 0) return;
            }
            Save();
        }

        // ------------------------------------------------------------ videos

        /// <summary>The videos known for a song (<see cref="LibrarySong.Key"/>); empty values when none are.</summary>
        public VideoChoice VideoFor(string songKey)
        {
            lock (_lock)
            {
                if (!_data.Videos.TryGetValue(songKey, out var choice)) return new VideoChoice();
                return new VideoChoice { Used = choice.Used, Rejected = choice.Rejected.ToList() };
            }
        }

        /// <summary>Notes the video chvideo just gave a song.</summary>
        public void SetUsedVideo(string songKey, string source)
        {
            if (string.IsNullOrEmpty(songKey) || string.IsNullOrEmpty(source)) return;
            lock (_lock)
            {
                if (!_data.Videos.TryGetValue(songKey, out var choice)) _data.Videos[songKey] = choice = new VideoChoice();
                choice.Used = source;
                choice.Rejected.RemoveAll(r => r == source);
            }
            Save();
        }

        /// <summary>
        /// The player deleted the song's video: the one it had (if known) is turned down, so Find Different Video skips
        /// it. Returns whether it was known.
        /// </summary>
        public bool RejectUsedVideo(string songKey)
        {
            bool known;
            lock (_lock)
            {
                if (!_data.Videos.TryGetValue(songKey, out var choice) || choice.Used.Length == 0) return false;
                if (!choice.Rejected.Contains(choice.Used)) choice.Rejected.Add(choice.Used);
                choice.Used = "";
                known = true;
            }
            Save();
            return known;
        }

        /// <summary>Forgets the videos turned down for a song, so a search may pick them again.</summary>
        public void ClearRejected(string songKey)
        {
            lock (_lock)
            {
                if (!_data.Videos.TryGetValue(songKey, out var choice) || choice.Rejected.Count == 0) return;
                choice.Rejected.Clear();
            }
            Save();
        }

        // ------------------------------------------------------------ download folders

        /// <summary>Download folders used before the current one, whose songs the Library screen still lists as downloads.</summary>
        public IReadOnlyList<string> EarlierDownloadFolders { get { lock (_lock) return _data.EarlierDownloadFolders.ToList(); } }

        public void AddEarlierDownloadFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return;
            lock (_lock)
            {
                if (_data.EarlierDownloadFolders.Any(f => DownloadFolderRules.SamePath(f, folder))) return;
                _data.EarlierDownloadFolders.Add(folder);
            }
            Save();
        }

        public void ForgetEarlierDownloadFolder(string folder)
        {
            lock (_lock)
            {
                if (_data.EarlierDownloadFolders.RemoveAll(f => DownloadFolderRules.SamePath(f, folder)) == 0) return;
            }
            Save();
        }

        /// <summary>
        /// Places songs were moved away from (the download folder moved), which YARG's library still lists until its
        /// next full rescan: their entries are left out, and the moved copies added in their place.
        /// </summary>
        public List<string> MovedAwayPlaces()
        {
            lock (_lock) return _data.MovedAway.Keys.ToList();
        }

        public void AddMovedAway(string place, DateTime now)
        {
            lock (_lock) _data.MovedAway[place] = now;
            Save();
        }

        /// <summary>Forgets places moved away from before <paramref name="rescan"/>, YARG's last full rescan: it knows.</summary>
        public void ForgetMovedAwayBefore(DateTime rescan)
        {
            lock (_lock)
            {
                var old = _data.MovedAway.Where(m => m.Value < rescan).Select(m => m.Key).ToList();
                if (old.Count == 0) return;
                foreach (string place in old) _data.MovedAway.Remove(place);
            }
            Save();
        }

        /// <summary>
        /// Songs moved from <paramref name="from"/> to <paramref name="to"/> (the download folder moved): their hidden
        /// entries and video choices follow them.
        /// </summary>
        public void Relocate(string from, string to)
        {
            lock (_lock)
            {
                foreach (var hidden in _data.Hidden)
                    hidden.Location = Moved(hidden.Location, from, to);
                foreach (var moved in _data.Removed.SelectMany(r => r.Moved))
                    moved.From = Moved(moved.From, from, to);
                _data.Videos = _data.Videos.ToDictionary(v => Moved(v.Key, from, to), v => v.Value, StringComparer.Ordinal);
            }
            Save();
        }

        /// <summary><paramref name="path"/> with <paramref name="from"/> replaced by <paramref name="to"/> where it starts with it.</summary>
        public static string Moved(string path, string from, string to)
        {
            if (string.IsNullOrEmpty(path) || !DownloadFolderRules.IsSameOrInside(path, from)) return path;
            string rest = path.Substring(from.TrimEnd('/', '\\').Length).TrimStart('/', '\\');
            return rest.Length == 0 ? to : Path.Combine(to, rest);
        }

        private void Save()
        {
            Version++;
            if (_path == null) return;
            try
            {
                string json;
                lock (_lock) json = JsonConvert.SerializeObject(_data, Formatting.Indented);
                Directory.CreateDirectory(Path.GetDirectoryName(_path) ?? ".");
                string temp = _path + ".tmp";
                File.WriteAllText(temp, json);
                if (File.Exists(_path)) File.Delete(_path);
                File.Move(temp, _path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // Not saved: the choices still hold for this session.
            }
        }
    }
}
