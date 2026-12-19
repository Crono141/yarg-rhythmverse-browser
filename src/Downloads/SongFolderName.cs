using System;
using System.Linq;
using System.Text;
using YargRhythmverseBrowser.Rhythmverse;

namespace YargRhythmverseBrowser.Downloads
{
    /// <summary>Folder names for installed songs: <c>&lt;Artist&gt; - &lt;Title&gt; [&lt;charter&gt;]</c>, safe on Windows and Linux.</summary>
    public static class SongFolderName
    {
        private const int MaxLength = 120;

        // Windows' forbidden characters, a superset of Linux's ('/' and NUL).
        private static readonly char[] Forbidden = { '<', '>', ':', '"', '/', '\\', '|', '?', '*' };

        public static string For(SongFile song)
        {
            string artist = Clean(song.Artist), title = Clean(song.Title), charter = Clean(song.Charter);
            string name = artist.Length > 0 && title.Length > 0 ? $"{artist} - {title}" : artist + title;
            if (name.Length == 0) name = "Rhythmverse " + Clean(song.FileId);
            if (charter.Length > 0) name += $" [{charter}]";
            if (name.Length > MaxLength) name = name.Substring(0, MaxLength).TrimEnd(' ', '.');
            return name;
        }

        /// <summary>A name like <see cref="For"/>'s, made unique with the file id when another song already has it.</summary>
        public static string WithId(SongFile song) => $"{For(song)} ({Clean(song.FileId).Substring(0, Math.Min(8, Clean(song.FileId).Length))})";

        /// <summary>Drops characters a file name can't hold, squeezes spaces, and trims what Windows trims (trailing dots and spaces).</summary>
        public static string Clean(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s ?? "")
            {
                if (char.IsControl(c)) continue;
                sb.Append(Forbidden.Contains(c) ? ' ' : c);
            }
            string cleaned = string.Join(" ", sb.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            return cleaned.Trim().TrimEnd('.', ' ');
        }
    }
}
