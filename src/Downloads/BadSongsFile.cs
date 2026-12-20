using System;
using System.Collections.Generic;
using System.IO;

namespace YargSongBrowser.Downloads
{
    /// <summary>
    /// Reads the bad-songs file YARG's scanner writes (<c>CacheHandler.WriteBadSongs</c>): "Total Errors: N", a blank
    /// line, then for each song its path, one or more lines of reason, and a blank line. The browser's own scan of the
    /// download folder writes one, which says why a download didn't become a song.
    /// </summary>
    public static class BadSongsFile
    {
        public static List<(string Path, string Reason)> Parse(string text)
        {
            var bad = new List<(string, string)>();
            if (string.IsNullOrEmpty(text)) return bad;
            string path = null;
            var reason = new List<string>();
            foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
            {
                string line = raw.TrimEnd();
                if (line.StartsWith("Total Errors:", StringComparison.Ordinal)) continue;
                if (line.Length == 0)
                {
                    if (path != null) bad.Add((path, string.Join(" ", reason)));
                    path = null;
                    reason.Clear();
                }
                else if (path == null) path = line;
                else reason.Add(line);
            }
            if (path != null) bad.Add((path, string.Join(" ", reason)));
            return bad;
        }

        /// <summary>YARG's reason in a few words for the player, the encryption one in particular.</summary>
        public static string Short(string reason)
        {
            if (string.IsNullOrEmpty(reason)) return "YARG couldn't read it";
            if (reason.IndexOf("encrypt", StringComparison.OrdinalIgnoreCase) >= 0) return "its audio is encrypted";
            if (reason.IndexOf("No audio", StringComparison.OrdinalIgnoreCase) >= 0) return "it has no audio";
            if (reason.IndexOf("No notes", StringComparison.OrdinalIgnoreCase) >= 0) return "it has no notes";
            return reason.TrimEnd('.');
        }

        /// <summary>The reason for the download in <paramref name="folder"/>, or null when nothing in it is listed.</summary>
        public static string ReasonFor(IEnumerable<(string Path, string Reason)> bad, string folder)
        {
            foreach (var (path, reason) in bad)
                if (DownloadFolderRules.IsSameOrInside(path, folder)) return reason;
            return null;
        }

        public static List<(string Path, string Reason)> Read(string file)
        {
            try { return File.Exists(file) ? Parse(File.ReadAllText(file)) : new List<(string, string)>(); }
            catch (IOException) { return new List<(string, string)>(); }
            catch (UnauthorizedAccessException) { return new List<(string, string)>(); }
        }
    }
}
