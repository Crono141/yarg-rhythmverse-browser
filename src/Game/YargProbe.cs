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

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static IReadOnlyList<string> SongFolders() => SettingsManager.Settings?.SongFolders?.ToArray() ?? new string[0];
    }
}
