// The NoInlining pattern for YARG-facing calls comes from YARG-Setlist-Bridge (src/SetlistProbe.cs),
// https://github.com/d4g/YARG-Setlist-Bridge, released under the Unlicense.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using YARG;
using YARG.Helpers;
using YARG.Settings;
using YARG.Song;

namespace YargSongBrowser.Game
{
    /// <summary>
    /// Reads YARG's public state for the startup log. Every method that names a YARG type is kept out of line, so
    /// when a YARG update renames something the JIT failure (MissingMethodException, TypeLoadException, ...) is
    /// thrown at the call site in <see cref="Plugin"/>, where it is caught, instead of breaking the plugin's own
    /// methods. Call these on Unity's main thread only.
    /// </summary>
    internal static class YargProbe
    {
        /// <summary>Null until YARG's persistent scene has started.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static string YargVersion() => GlobalVariables.Instance != null ? GlobalVariables.Instance.CurrentVersion : null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static string CurrentScene() => GlobalVariables.Instance != null ? GlobalVariables.Instance.CurrentScene.ToString() : null;

        /// <summary>
        /// Whether YARG's startup loading screen is up. The first library scan (a quick scan from songcache.bin) runs
        /// behind it, so SongContainer.Count is only meaningful once it has gone. Null before the screen exists.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool? LoadingScreenActive() => LoadingScreen.Instance != null ? LoadingScreen.IsActive : (bool?) null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int SongCount() => SongContainer.Count;

        /// <summary>YARG's data folder (holds songcache.bin); ends in release, nightly or dev depending on the build.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static string DataFolder() => PathHelper.PersistentDataPath;

        /// <summary>YARG's own song cache, rewritten by each full rescan.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static string SongCachePath() => PathHelper.SongCachePath;

        /// <summary>
        /// The library's song list as YARG holds it: a new array after each rescan, so the reference says whether it
        /// changed. Main thread.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static object LibrarySongs() => SongContainer.Songs;

        /// <summary>Artist, title and charter of each song in <paramref name="songs"/> (from <see cref="LibrarySongs"/>).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static List<(string Artist, string Title, string Charter)> LibraryNames(object songs)
        {
            var list = new List<(string, string, string)>();
            if (songs is YARG.Core.Song.SongEntry[] entries)
                foreach (var entry in entries)
                    if (entry != null) list.Add((entry.Artist.Original, entry.Name.Original, entry.Charter.Original));
            return list;
        }

        /// <summary>
        /// Every song in <paramref name="songs"/> (from <see cref="LibrarySongs"/>) as the Library screen works with them.
        /// Main thread; a copy of a few fields per song.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static List<YargSongBrowser.Manage.LibrarySong> LibraryEntries(object songs)
        {
            var list = new List<YargSongBrowser.Manage.LibrarySong>();
            if (!(songs is YARG.Core.Song.SongEntry[] entries)) return list;
            foreach (var entry in entries)
            {
                if (entry == null) continue;
                list.Add(Entry(entry));
            }
            return list;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static YargSongBrowser.Manage.LibrarySong Entry(YARG.Core.Song.SongEntry entry) => new YargSongBrowser.Manage.LibrarySong
        {
            Hash = entry.Hash.ToString(),
            Title = entry.Name.Original ?? "",
            Artist = entry.Artist.Original ?? "",
            Album = entry.Album.Original ?? "",
            Charter = entry.Charter.Original ?? "",
            Genre = entry.Genre.Original ?? "",
            Source = entry.Source.Original ?? "",
            Playlist = entry.Playlist.Original ?? "",
            Year = entry.YearAsNumber > 0 && entry.YearAsNumber < 10000 ? entry.YearAsNumber : (int?) null,
            LengthMs = entry.SongLengthMilliseconds,
            Kind = entry.SubType switch
            {
                YARG.Core.Song.EntryType.Sng => YargSongBrowser.Manage.SongKind.Sng,
                YARG.Core.Song.EntryType.ExCON => YargSongBrowser.Manage.SongKind.ExCon,
                YARG.Core.Song.EntryType.CON => YargSongBrowser.Manage.SongKind.Con,
                _ => YargSongBrowser.Manage.SongKind.Folder,
            },
            Location = entry.ActualLocation ?? "",
            SubName = (entry as YARG.Core.Song.RBCONEntry)?.SubName ?? "",
        };

        /// <summary>
        /// Plays a library song as YARG's music library does (its <c>SongViewType.PrimaryButtonClick</c>): not practice,
        /// no replay, the song set, then difficulty select. False if YARG's song list doesn't have it (hidden, or gone
        /// since). Main thread.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool Play(YargSongBrowser.Manage.LibrarySong song)
        {
            YARG.Core.Song.SongEntry found = null;
            foreach (var entry in SongContainer.Songs)
            {
                if (entry == null || entry.ActualLocation != song.Location) continue;
                if (song.SubName.Length > 0 && (entry as YARG.Core.Song.RBCONEntry)?.SubName != song.SubName) continue;
                if (!string.Equals(entry.Hash.ToString(), song.Hash, System.StringComparison.OrdinalIgnoreCase)) continue;
                found = entry;
                break;
            }
            if (found == null) return false;
            GlobalVariables.State.IsPractice = false;
            GlobalVariables.State.CurrentReplay = null;
            GlobalVariables.State.PlayingWithReplay = false;
            GlobalVariables.State.SetPlaybackSong(found);
            ReturnToSongAfterwards(found);
            YARG.Menu.MenuManager.Instance.PushMenu(YARG.Menu.MenuManager.Menu.DifficultySelect);
            return true;
        }

        /// <summary>
        /// After the song YARG reopens Quickplay's music library: have it select this song there, as it does for a song
        /// played from its own list (its public RequestGoToCurrentlyPlaying, which the main menu's "go to currently
        /// playing" uses too). Without it, the library opens where it was. Fails soft.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReturnToSongAfterwards(YARG.Core.Song.SongEntry song)
        {
            try
            {
                YARG.Menu.MusicLibrary.MusicLibraryMenu.ResetMainLibraryIndex();
                YARG.Menu.MusicLibrary.MusicLibraryMenu.SetReload(YARG.Menu.MusicLibrary.MusicLibraryReloadState.Partial);
                YARG.Menu.MusicLibrary.MusicLibraryMenu.RequestGoToCurrentlyPlaying(song);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning($"Quickplay won't select the song after it ends: {e.Message}");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static IReadOnlyList<string> SongFolders() => SettingsManager.Settings?.SongFolders?.ToArray() ?? new string[0];
    }
}
