using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using YargSongBrowser.Previews;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Browse
{
    /// <summary>Whether a song from a source is already in the player's YARG library.</summary>
    public enum LibraryState
    {
        None,
        /// <summary>The library has this song, but charted by someone else (or as another version).</summary>
        OtherChart,
        /// <summary>The library has this chart: same song, same title and charter.</summary>
        SameChart,
    }

    /// <summary>
    /// The player's whole YARG library (every song folder, not only the browser's downloads), indexed by artist and
    /// title, for marking or hiding songs they already have (Crono141, 2026-12-20). A source's file hashes can't be
    /// compared with YARG's chart hashes, so matching is by name: case, accents, punctuation and spacing ignored.
    /// The song is the artist plus the title without bracketed parts, so "Bless the Child (2x Bass Pedal)" is the same
    /// song as "Bless the Child"; the same chart also needs the full title and the charter to match.
    /// </summary>
    public sealed class LibraryIndex
    {
        public static readonly LibraryIndex Empty = new LibraryIndex(new Dictionary<string, HashSet<string>>(), 0);

        /// <summary>Song key → "full title|charter" keys of the library's charts of it.</summary>
        private readonly Dictionary<string, HashSet<string>> _charts;

        /// <summary>How many library songs were indexed.</summary>
        public int Count { get; }

        private LibraryIndex(Dictionary<string, HashSet<string>> charts, int count)
        {
            _charts = charts;
            Count = count;
        }

        /// <summary>Builds the index from the library's (artist, title, charter). Thread-safe to call off the main thread.</summary>
        public static LibraryIndex Build(IEnumerable<(string Artist, string Title, string Charter)> songs)
        {
            var charts = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            int count = 0;
            foreach (var (artist, title, charter) in songs)
            {
                string song = SongKey(artist, title);
                if (song == null) continue;
                count++;
                if (!charts.TryGetValue(song, out var set)) charts[song] = set = new HashSet<string>(StringComparer.Ordinal);
                set.Add(ChartKey(title, charter));
            }
            return new LibraryIndex(charts, count);
        }

        public LibraryState Find(SongFile song)
        {
            if (song == null) return LibraryState.None;
            string key = SongKey(song.Artist, song.Title);
            if (key == null || !_charts.TryGetValue(key, out var set)) return LibraryState.None;
            return set.Contains(ChartKey(song.Title, song.Charter)) ? LibraryState.SameChart : LibraryState.OtherChart;
        }

        /// <summary>Artist and title without bracketed parts; null when either is empty.</summary>
        public static string SongKey(string artist, string title)
        {
            string a = PreviewMatch.Key(artist), t = PreviewMatch.Key(title);
            return a.Length == 0 || t.Length == 0 ? null : a + "|" + t;
        }

        /// <summary>The full title (brackets kept: a "(2x Bass Pedal)" chart is a different chart) and the charter.</summary>
        private static string ChartKey(string title, string charter) => Letters(title) + "|" + Letters(charter);

        private static string Letters(string text)
        {
            var sb = new StringBuilder();
            foreach (char c in (text ?? "").Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }
    }
}
