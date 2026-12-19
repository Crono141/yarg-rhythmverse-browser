using System;
using System.Collections.Generic;
using System.IO;
using YargRhythmverseBrowser.Rhythmverse;

namespace YargRhythmverseBrowser.Downloads
{
    /// <summary>
    /// What's already in the songs folder, from its <c>rhythmverse.json</c> records: for "In library" badges and to skip
    /// downloading the same file twice (by file id, or by Rhythmverse's file hash when the same file was re-listed).
    /// </summary>
    public sealed class InstalledIndex
    {
        private readonly string _root;
        private readonly object _lock = new object();
        private Dictionary<string, InstalledSong> _byFileId = new Dictionary<string, InstalledSong>(StringComparer.Ordinal);
        private Dictionary<string, InstalledSong> _byHash = new Dictionary<string, InstalledSong>(StringComparer.OrdinalIgnoreCase);

        public InstalledIndex(string songsRoot)
        {
            _root = songsRoot;
            Refresh();
        }

        public int Count { get { lock (_lock) return _byFileId.Count; } }

        /// <summary>Reads every <c>&lt;root&gt;/*/rhythmverse.json</c> again.</summary>
        public void Refresh()
        {
            var byId = new Dictionary<string, InstalledSong>(StringComparer.Ordinal);
            var byHash = new Dictionary<string, InstalledSong>(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(_root))
            {
                foreach (var folder in Directory.GetDirectories(_root))
                {
                    var record = InstallRecord.Read(folder);
                    if (record == null || record.FileId.Length == 0) continue;
                    var song = new InstalledSong { Folder = folder, Record = record };
                    byId[record.FileId] = song;
                    if (record.GameFileHash.Length > 0) byHash[record.GameFileHash] = song;
                }
            }
            lock (_lock)
            {
                _byFileId = byId;
                _byHash = byHash;
            }
        }

        public void Add(string folder, InstallRecord record)
        {
            lock (_lock)
            {
                var song = new InstalledSong { Folder = folder, Record = record };
                _byFileId[record.FileId] = song;
                if (record.GameFileHash.Length > 0) _byHash[record.GameFileHash] = song;
            }
        }

        /// <summary>The installed copy of this file, or null.</summary>
        public InstalledSong Find(SongFile song)
        {
            lock (_lock)
            {
                if (_byFileId.TryGetValue(song.FileId, out var installed)) return installed;
                if (song.GameFileHash.Length > 0 && _byHash.TryGetValue(song.GameFileHash, out installed)) return installed;
                return null;
            }
        }

        public bool IsInstalled(SongFile song) => Find(song) != null;
    }

    public sealed class InstalledSong
    {
        public string Folder;
        public InstallRecord Record;

        /// <summary>Rhythmverse changed the file since it was downloaded (Phase 5 builds on this).</summary>
        public bool IsOutdated(SongFile current) =>
            current.FileUpdated.Length > 0 && Record.FileUpdated.Length > 0 &&
            string.CompareOrdinal(current.FileUpdated, Record.FileUpdated) > 0;
    }
}
