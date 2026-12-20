using System;
using System.IO;

namespace YargSongBrowser.Downloads
{
    /// <summary>
    /// Where downloads go, without Unity or YARG: the default folder, turning what the player typed into a full path,
    /// and checking a folder can be used. The in-game side (YARG's song folders, the settings page) is in
    /// src/Game/DownloadFolder.cs.
    /// </summary>
    public static class DownloadFolderRules
    {
        /// <summary>The file written and deleted to check a folder is writable.</summary>
        public const string WriteTestFile = ".song-browser-write-test";

        /// <summary>
        /// <c>~/YARG Songs/Downloads</c> on Linux and macOS, <c>Documents\YARG Songs\Downloads</c> on Windows: visible in
        /// the file manager, and outside YARG's install and data folders so launcher updates never touch it.
        /// </summary>
        public static string DefaultFolder(bool windows, string home, string documents)
        {
            string parent = windows && !string.IsNullOrEmpty(documents) ? documents : home;
            return Path.Combine(parent, "YARG Songs", "Downloads");
        }

        public static string DefaultFolder() => DefaultFolder(
            IsWindows,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));

        public static bool IsWindows => Path.DirectorySeparatorChar == '\\';

        /// <summary>
        /// A full path from what the player typed or pasted: trims spaces and surrounding quotes, expands a leading
        /// <c>~</c>, drops trailing separators. Null if it is empty or not an absolute path.
        /// </summary>
        public static string Normalize(string input, string home)
        {
            if (input == null) return null;
            string path = input.Trim();
            if (path.Length >= 2 && (path[0] == '"' || path[0] == '\'') && path[path.Length - 1] == path[0])
                path = path.Substring(1, path.Length - 2).Trim();
            if (path.Length == 0) return null;

            if (path == "~") path = home;
            else if (path.StartsWith("~/") || path.StartsWith("~\\")) path = Path.Combine(home, path.Substring(2));

            if (!Path.IsPathRooted(path)) return null;
            try
            {
                path = Path.GetFullPath(path);
            }
            catch (Exception)
            {
                return null; // invalid characters and the like
            }
            return TrimEnd(path);
        }

        /// <summary>Whether <paramref name="path"/> is <paramref name="root"/> or somewhere inside it.</summary>
        public static bool IsSameOrInside(string path, string root, bool ignoreCase)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(root)) return false;
            string p = TrimEnd(path), r = TrimEnd(root);
            var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!p.StartsWith(r, comparison)) return false;
            return p.Length == r.Length || IsSeparator(p[r.Length]) || (r.Length > 0 && IsSeparator(r[r.Length - 1]));
        }

        public static bool IsSameOrInside(string path, string root) => IsSameOrInside(path, root, IsWindows);

        /// <summary>Whether two paths name the same folder, ignoring a trailing separator (and case on Windows).</summary>
        public static bool SamePath(string a, string b, bool ignoreCase)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            return string.Equals(TrimEnd(a), TrimEnd(b), ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }

        public static bool SamePath(string a, string b) => SamePath(a, b, IsWindows);

        /// <summary>
        /// Creates the folder if needed and checks a file can be written in it. Returns null if it can be used,
        /// otherwise a short reason for the player. Blocking: call it off Unity's main thread.
        /// </summary>
        public static string Prepare(string path)
        {
            try
            {
                Directory.CreateDirectory(path);
                string test = Path.Combine(path, WriteTestFile);
                File.WriteAllText(test, "");
                File.Delete(test);
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return "No permission to write there.";
            }
            catch (Exception e) when (e is IOException || e is NotSupportedException || e is ArgumentException)
            {
                return "Can't write there: " + e.Message;
            }
        }

        private static string TrimEnd(string path)
        {
            // Keep a root as it is ("/", "C:\").
            while (path.Length > 1 && IsSeparator(path[path.Length - 1]) && path != Path.GetPathRoot(path))
                path = path.Substring(0, path.Length - 1);
            return path;
        }

        private static bool IsSeparator(char c) => c == '/' || c == '\\';
    }
}
