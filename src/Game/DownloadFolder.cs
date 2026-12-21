using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using YARG.Helpers;
using YARG.Settings;
using YargSongBrowser.Downloads;

namespace YargSongBrowser.Game
{
    /// <summary>
    /// The download folder in game: the <c>[Downloads] Folder</c> setting, and keeping that folder among YARG's song
    /// folders so downloads are permanent library songs. Path rules are in <see cref="DownloadFolderRules"/>.
    /// Main thread only, except where noted.
    /// </summary>
    internal static class DownloadFolder
    {
        /// <summary>The folder downloads go to: the setting, or the default if the setting is empty or unusable.</summary>
        public static string Current
        {
            get
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                return DownloadFolderRules.Normalize(Plugin.FolderSetting?.Value, home) ?? DownloadFolderRules.DefaultFolder();
            }
        }

        /// <summary>Whether the folder is one of YARG's song folders or inside one, so YARG scans it.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool InYargSongFolders(string path) =>
            SettingsManager.Settings?.SongFolders?.Any(f => DownloadFolderRules.IsSameOrInside(path, f)) ?? false;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AddToYargSongFolders(string path)
        {
            SettingsManager.Settings.SongFolders.Add(path);
            SettingsManager.SaveSettings();
        }

        /// <summary>
        /// Adds the download folder to YARG's song folders once it exists (after the first download), so downloads are
        /// library songs even when YARG starts without the plugin. Done once per folder: the folder added is remembered
        /// in <c>[Downloads] AddedToSongFolders</c>, so a player who takes it out of YARG's song folders isn't
        /// overruled. Main thread only; fails soft. True if it added the folder now.
        /// </summary>
        public static bool AddAutomatically()
        {
            try
            {
                string path = Current;
                if (Plugin.AddedSetting == null || !System.IO.Directory.Exists(path)) return false;
                if (DownloadFolderRules.SamePath(Plugin.AddedSetting.Value, path)) return false;
                if (Forbidden(path) != null) return false;
                if (InYargSongFolders(path))
                {
                    Plugin.AddedSetting.Value = path;
                    return false;
                }
                AddToYargSongFolders(path);
                Plugin.AddedSetting.Value = path;
                Plugin.Log.LogInfo($"Added the download folder {path} to YARG's song folders.");
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not add the download folder to YARG's song folders: {e.Message}");
                return false;
            }
        }

        /// <summary>
        /// Takes <paramref name="path"/> out of YARG's song folders, where it's listed as it is (not a folder above it).
        /// True if it was there. Main thread only; fails soft.
        /// </summary>
        public static bool RemoveFromYargSongFolders(string path)
        {
            try
            {
                return RemoveSongFolder(path);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not take {path} out of YARG's song folders: {e.Message}");
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool RemoveSongFolder(string path)
        {
            var folders = SettingsManager.Settings?.SongFolders;
            if (folders == null) return false;
            int removed = folders.RemoveAll(f => DownloadFolderRules.SamePath(f, path));
            if (removed == 0) return false;
            SettingsManager.SaveSettings();
            Plugin.Log.LogInfo($"Took {path} out of YARG's song folders.");
            return true;
        }

        /// <summary>Null if the folder may be used, otherwise why not, for the player.</summary>
        public static string Forbidden(string path)
        {
            if (DownloadFolderRules.IsSameOrInside(path, BepInEx.Paths.GameRootPath))
                return "That's inside YARG's install folder, which YARG updates replace.";
            string data = Safe(YargData);
            if (data != null && DownloadFolderRules.IsSameOrInside(path, data))
                return "That's inside YARG's data folder.";
            string setlists = Safe(Setlists);
            if (!string.IsNullOrEmpty(setlists) && DownloadFolderRules.IsSameOrInside(path, setlists))
                return "That's the launcher's setlist folder, which the launcher manages.";
            return null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string YargData() => PathHelper.PersistentDataPath;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string Setlists() => PathHelper.SetlistPath;

        private static string Safe(Func<string> read)
        {
            try { return read(); }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// Makes <paramref name="input"/> the download folder: checks it, creates it and tests it can be written
        /// (off the main thread), saves the setting, and adds it to YARG's song folders if YARG doesn't already scan
        /// it. Songs already downloaded stay where they are. Call from the main thread; Unity's synchronization
        /// context brings the result back to it.
        /// </summary>
        public static async Task<Outcome> Use(string input)
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string path = DownloadFolderRules.Normalize(input, home);
            if (path == null) return Outcome.Fail("Type a full path, like ~/YARG Songs/Downloads.");
            string forbidden = Forbidden(path);
            if (forbidden != null) return Outcome.Fail(forbidden);

            string error = await Task.Run(() => DownloadFolderRules.Prepare(path));
            if (error != null) return Outcome.Fail(error);

            Plugin.FolderSetting.Value = path;
            Plugin.Log.LogInfo($"Download folder: {path}");

            bool added = false;
            try
            {
                if (InYargSongFolders(path)) Plugin.AddedSetting.Value = path;
                else
                {
                    AddToYargSongFolders(path);
                    added = true;
                    Plugin.AddedSetting.Value = path;
                    Plugin.Log.LogInfo($"Added {path} to YARG's song folders.");
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not add {path} to YARG's song folders: {e}");
                return new Outcome(path, null, "Saved, but it couldn't be added to YARG's song folders. Add it in YARG's Settings, Songs.");
            }
            return new Outcome(path, null, added ? "Added to YARG's song folders." : null);
        }

        internal sealed class Outcome
        {
            public readonly string Path;
            public readonly string Error;
            public readonly string Note;

            public Outcome(string path, string error, string note)
            {
                Path = path;
                Error = error;
                Note = note;
            }

            public static Outcome Fail(string error) => new Outcome(null, error, null);
        }
    }
}
