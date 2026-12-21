// The library injection (a prefix on SongSorting.SortEntries, a deferred re-sort on MusicLibraryMenu.OnEnable) is
// adapted from YargNetplay (src/Game/ReceivedLibrary.cs), https://github.com/Johnnycyan/YargNetplay, MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using UnityEngine;
using YARG.Core.Song;
using YARG.Core.Song.Cache;
using YARG.Menu.MusicLibrary;
using YARG.Settings;
using YARG.Song;
using YargSongBrowser.Downloads;

namespace YargSongBrowser.Game
{
    /// <summary>
    /// Makes downloaded songs playable without a rescan (Phase 3, docs/LIBRARY.md).
    ///
    /// YARG's startup scan only reads its songcache.bin, so a song downloaded since its last full rescan isn't in the
    /// library. The browser scans its download folder with YARG's own scanner (<c>CacheHandler.RunScan</c>) and its
    /// own cache and bad-songs files, so YARG's are never touched; then adds the songs YARG doesn't already have to the
    /// in-memory library right before YARG sorts it. Once the player does a full rescan YARG has them itself and the
    /// browser adds nothing, so there are never duplicates.
    ///
    /// The scan runs after each download and once after YARG's startup scan, off the main thread, never while YARG's
    /// loading screen (its own scan) is up, and one at a time.
    /// </summary>
    internal static class DownloadLibrary
    {
        private static readonly string Folder = Path.Combine(BepInEx.Paths.CachePath, "YargSongBrowser");
        private static string CachePath => Path.Combine(Folder, "downloads-songcache.bin");
        private static string BadSongsPath => Path.Combine(Folder, "downloads-badsongs.txt");
        private static string ChangedPath => Path.Combine(Folder, "downloads-changed.txt");

        // Song folders whose files changed after YARG may have listed them (a music video added: chvideo rewrites
        // song.ini). YARG refuses to load a song whose song.ini changed since it was scanned (YARG.Core's
        // UnpackedIniEntry.GetChartData checks the file's last write time), and the song's hash doesn't change, so the
        // library's old entry has to be swapped for this scan's. Kept until YARG's own full rescan has caught up: its
        // songcache.bin is newer than the change.
        private static Dictionary<string, DateTime> _changed;

        private static List<SongEntry> _songs = new List<SongEntry>();
        private static readonly List<SongEntry> Injected = new List<SongEntry>();
        private static List<(string Path, string Reason)> _bad = new List<(string, string)>();
        private static bool _resortPending;
        private static bool _scanning, _scanAgain;
        private static bool _installed;

        /// <summary>False when this YARG lacks what injection needs; downloads then need a library refresh.</summary>
        public static bool Active => _installed;

        /// <summary>Patches SortEntries and MusicLibraryMenu.OnEnable. False (and logged) if either is missing.</summary>
        public static bool Install(Harmony harmony)
        {
            var sort = AccessTools.Method("YARG.Menu.MusicLibrary.SongSorting:SortEntries");
            var enable = AccessTools.Method("YARG.Menu.MusicLibrary.MusicLibraryMenu:OnEnable");
            var scan = AccessTools.Method("YARG.Core.Song.Cache.CacheHandler:RunScan");
            if (sort == null || enable == null || scan == null)
            {
                Plugin.Log.LogWarning("YARG's song sorting or scanner wasn't found, so downloads need a library refresh to play.");
                return false;
            }
            harmony.Patch(sort, prefix: new HarmonyMethod(typeof(DownloadLibrary), nameof(SortEntriesPrefix)));
            harmony.Patch(enable, prefix: new HarmonyMethod(typeof(DownloadLibrary), nameof(LibraryEnablePrefix)));
            _installed = true;
            return true;
        }

        // ------------------------------------------------------------ scanning

        /// <summary>
        /// Notes that a song folder's files changed (a music video was added), so its library entry is replaced by the
        /// next scan's even though its hash is the same. Call <see cref="RescanAsync"/> afterwards.
        /// </summary>
        public static void MarkChanged(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return;
            LoadChanged();
            _changed[folder] = DateTime.UtcNow;
            SaveChanged();
        }

        private static void LoadChanged()
        {
            if (_changed != null) return;
            _changed = new Dictionary<string, DateTime>(StringComparer.Ordinal);
            try
            {
                if (!File.Exists(ChangedPath)) return;
                foreach (string line in File.ReadAllLines(ChangedPath))
                {
                    int tab = line.IndexOf('\t');
                    if (tab > 0 && long.TryParse(line.Substring(0, tab), out long ticks))
                        _changed[line.Substring(tab + 1)] = new DateTime(ticks, DateTimeKind.Utc);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Couldn't read {ChangedPath}: {e.Message}");
            }
        }

        private static void SaveChanged()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllLines(ChangedPath, _changed.Select(c => c.Value.Ticks + "\t" + c.Key));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Couldn't write {ChangedPath}: {e.Message}");
            }
        }

        /// <summary>Forgets changes that YARG's own song cache, rewritten by a full rescan since, already has.</summary>
        private static void ForgetChangesYargHas()
        {
            LoadChanged();
            if (_changed.Count == 0) return;
            DateTime cache;
            try
            {
                string path = YargProbe.SongCachePath();
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
                cache = File.GetLastWriteTimeUtc(path);
            }
            catch (Exception)
            {
                return;
            }
            int before = _changed.Count;
            foreach (var folder in _changed.Where(c => c.Value < cache).Select(c => c.Key).ToList()) _changed.Remove(folder);
            if (_changed.Count != before) SaveChanged();
        }

        /// <summary>This scan's songs in folders whose files changed: they replace whatever the library holds for them.</summary>
        private static HashSet<SongEntry> ChangedSongs()
        {
            var songs = new HashSet<SongEntry>();
            if (_changed == null || _changed.Count == 0) return songs;
            foreach (var song in _songs)
                if (_changed.Keys.Any(folder => DownloadFolderRules.IsSameOrInside(song.ActualLocation, folder))) songs.Add(song);
            return songs;
        }

        /// <summary>The reason YARG gave for the download in <paramref name="folder"/>, if it couldn't become a song.</summary>
        public static string CantPlayReason(string folder) => _bad.Count == 0 ? null : BadSongsFile.ReasonFor(_bad, folder);

        /// <summary>Whether the last scan found a playable song in <paramref name="folder"/>.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool HasSongIn(string folder) =>
            _songs.Any(s => DownloadFolderRules.IsSameOrInside(s.ActualLocation, folder));

        /// <summary>
        /// Scans the download folder and puts its songs in the library. A request while a scan runs makes one more
        /// scan afterwards. Main thread; returns when the songs are known (not necessarily shown yet).
        /// </summary>
        public static async Task RescanAsync(string downloadFolder)
        {
            if (!_installed || string.IsNullOrEmpty(downloadFolder)) return;
            if (_scanning)
            {
                // The running scan goes round once more (see the loop below); wait for that so the caller's download is in it.
                _scanAgain = true;
                while (_scanning) await Task.Delay(100);
                return;
            }
            _scanning = true;
            try
            {
                do
                {
                    _scanAgain = false;
                    // Never alongside YARG's own scan: CacheHandler keeps static progress state its loading screen reads.
                    while (YargProbe.LoadingScreenActive() == true) await Task.Delay(500);

                    if (!Directory.Exists(downloadFolder)) { _songs = new List<SongEntry>(); continue; }
                    bool fullDirectoryPlaylists = FullDirectoryPlaylists();
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    var songs = await Task.Run(() => Scan(downloadFolder, fullDirectoryPlaylists));
                    _bad = await Task.Run(() => BadSongsFile.Read(BadSongsPath));
                    _songs = songs;
                    ForgetChangesYargHas();
                    Plugin.Log.LogInfo($"Download folder scanned: {songs.Count} songs, {_bad.Count} that YARG can't play, in {watch.ElapsedMilliseconds} ms.");
                    Refresh();
                } while (_scanAgain);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Scanning the download folder failed; downloads need a library refresh to play. {e}");
            }
            finally
            {
                _scanning = false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<SongEntry> Scan(string folder, bool fullDirectoryPlaylists)
        {
            Directory.CreateDirectory(Folder);
            // A full scan (tryQuickScan: false) that still reuses this cache for folders it has seen.
            var cache = CacheHandler.RunScan(false, CachePath, BadSongsPath, fullDirectoryPlaylists, new List<string> { folder });
            return cache.Entries.Values.SelectMany(list => list).ToList();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool FullDirectoryPlaylists()
        {
            try { return SettingsManager.Settings.UseFullDirectoryForPlaylists.Value; }
            catch (Exception) { return false; }
        }

        // ------------------------------------------------------------ the library

        /// <summary>
        /// Re-sorts the library so downloaded songs appear. Re-sorting runs YARG's whole sort on the main thread (seconds
        /// with a big library), so it's skipped when it would change nothing, done at once only while the music library
        /// is open, and otherwise when it next opens (<see cref="LibraryEnablePrefix"/>).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Refresh()
        {
            if (!NeedsResort()) return;
            _resortPending = true;
            MusicLibraryMenu.SetReload(MusicLibraryReloadState.Full);

            var library = UnityEngine.Object.FindAnyObjectByType<MusicLibraryMenu>(FindObjectsInactive.Exclude);
            if (library == null) return;
            ResortIfPending();
            library.RefreshAndReselect(preserveSelectedIndex: true);
        }

        /// <summary>
        /// Some downloaded song isn't in the library yet (by hash). An updated song has a new hash, so this also catches
        /// a library still holding its older copy.
        /// </summary>
        private static bool NeedsResort()
        {
            var byHash = SongContainer.SongsByHash;
            if (byHash == null || byHash.Count == 0) return false; // not scanned yet: its own sort adds them
            foreach (var song in _songs)
                if (!byHash.ContainsKey(song.Hash)) return true;
            // A changed song whose library entry is still the old one (same hash, another object).
            foreach (var song in ChangedSongs())
                if (!byHash.TryGetValue(song.Hash, out var listed) || !listed.Contains(song)) return true;
            return false;
        }

        private static void ResortIfPending()
        {
            if (!_resortPending) return;
            _resortPending = false;
            SongContainer.RequestContainerRefresh();
        }

        /// <summary>A re-sort put off while the library was closed happens before the library reads the song lists.</summary>
        private static void LibraryEnablePrefix()
        {
            try { ResortIfPending(); }
            catch (Exception e) { Plugin.Log.LogWarning($"Adding downloads to the library failed: {e.Message}"); }
        }

        /// <summary>Right before YARG sorts its songs: take out what was added last time, add the downloads it lacks.</summary>
        private static void SortEntriesPrefix(SongCache cache)
        {
            try
            {
                foreach (var song in Injected)
                {
                    if (cache.Entries.TryGetValue(song.Hash, out var list))
                    {
                        list.Remove(song);
                        if (list.Count == 0) cache.Entries.Remove(song.Hash);
                    }
                }
                Injected.Clear();

                // A download YARG lists at the same place with another hash is an older copy, from before the song was
                // updated: YARG's cache still has the old files' entry. The fresh scan's entry takes its place, or the song
                // would show twice until the next rescan (and the old entry may no longer load).
                // Keyed by location with every fresh hash there: all songs of a CON pack share the CON's path.
                var mine = new Dictionary<string, HashSet<HashWrapper>>(StringComparer.Ordinal);
                foreach (var song in _songs)
                {
                    if (!mine.TryGetValue(song.ActualLocation, out var hashes)) mine[song.ActualLocation] = hashes = new HashSet<HashWrapper>();
                    hashes.Add(song.Hash);
                }
                // Songs whose files changed (a video added): any other entry at their place is out of date, hash or not.
                var changed = ChangedSongs();
                var changedPlaces = new HashSet<string>(changed.Select(s => s.ActualLocation), StringComparer.Ordinal);
                int replaced = 0;
                foreach (var hash in cache.Entries.Keys.ToList())
                {
                    var list = cache.Entries[hash];
                    int removed = list.RemoveAll(e =>
                        (mine.TryGetValue(e.ActualLocation, out var fresh) && !fresh.Contains(e.Hash)) ||
                        (changedPlaces.Contains(e.ActualLocation) && !changed.Contains(e)));
                    if (removed == 0) continue;
                    replaced += removed;
                    if (list.Count == 0) cache.Entries.Remove(hash);
                }

                foreach (var song in _songs)
                {
                    if (cache.Entries.TryGetValue(song.Hash, out var existing))
                    {
                        // YARG has it (a rescan picked it up): its copy wins, unless the song changed since.
                        if (!changed.Contains(song) || existing.Contains(song)) continue;
                        existing.Add(song);
                    }
                    else
                    {
                        cache.Entries[song.Hash] = new List<SongEntry> { song };
                    }
                    Injected.Add(song);
                }
                if (Injected.Count > 0 || replaced > 0)
                    Plugin.Log.LogInfo($"Added {Injected.Count} downloaded songs to the library" +
                                       (replaced > 0 ? $", replacing {replaced} older copies of updated songs." : "."));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Adding downloads to the library failed: {e.Message}");
            }
        }
    }
}
