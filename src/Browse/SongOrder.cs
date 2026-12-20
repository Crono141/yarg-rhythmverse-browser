using System;
using System.Collections.Generic;
using System.Globalization;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Browse
{
    /// <summary>
    /// How the browser orders loaded songs for each sort, so that sections (<see cref="Sections"/>) come out whole and
    /// in order. Text compares like a library would: case and accents ignored, empty values last. Ties go to the next
    /// field (title, then artist), then, between charts of the same song, the better chart first
    /// (<see cref="BetterChartFirst"/>).
    /// </summary>
    public static class SongOrder
    {

        public static IComparer<SongFile> For(SongSort sort, bool descending) =>
            Comparer<SongFile>.Create((a, b) => CompareSongs(a, b, sort, descending));

        private static int CompareSongs(SongFile a, SongFile b, SongSort sort, bool descending)
        {
            int primary = ComparePrimary(a, b, sort, descending);
            if (primary != 0) return primary;

            int c = sort == SongSort.Title ? Text(a.Artist, b.Artist) : Text(a.Title, b.Title);
            if (c == 0 && sort != SongSort.Title) c = Text(a.Artist, b.Artist);
            if (c != 0) return c;
            return BetterChartFirst(a, b);
        }

        /// <summary>
        /// Only the sorted value (the artist when sorting by artist, ...), in the sort's direction, missing values
        /// last; 0 when it's the same. Used to tell how far the source's paging has got.
        /// </summary>
        public static int ComparePrimary(SongFile a, SongFile b, SongSort sort, bool descending)
        {
            // Songs missing the sorted value go last whichever way the sort runs.
            bool missingA = Missing(a, sort), missingB = Missing(b, sort);
            if (missingA != missingB) return missingA ? 1 : -1;

            int primary = missingA ? 0 : sort switch
            {
                SongSort.Title => Then(LetterRank(a.Title).CompareTo(LetterRank(b.Title)), () => Text(a.Title, b.Title)),
                SongSort.Artist => Text(a.Artist, b.Artist),
                SongSort.Charter => Text(a.Charter, b.Charter),
                SongSort.Length => a.SongLengthSeconds.Value.CompareTo(b.SongLengthSeconds.Value),
                SongSort.ReleaseDate => a.Year.Value.CompareTo(b.Year.Value),
                SongSort.MostDownloaded => a.Downloads.Value.CompareTo(b.Downloads.Value),
                SongSort.MostThanked => a.Thanks.Value.CompareTo(b.Thanks.Value),
                _ => string.CompareOrdinal(a.FileUpdated, b.FileUpdated),
            };
            return descending ? -primary : primary;
        }

        /// <summary>
        /// Between charts of the same song: formats YARG can always play before Rock Band CONs, then the most thanked,
        /// then the most downloaded.
        /// </summary>
        public static int BetterChartFirst(SongFile a, SongFile b)
        {
            int c = (a.IsCon == true ? 1 : 0).CompareTo(b.IsCon == true ? 1 : 0);
            if (c == 0) c = (b.Thanks ?? 0).CompareTo(a.Thanks ?? 0);
            if (c == 0) c = (b.Downloads ?? 0).CompareTo(a.Downloads ?? 0);
            return c;
        }

        /// <summary>The song has nothing to sort by for this sort (no artist, no downloads...): such songs go last.</summary>
        public static bool Missing(SongFile song, SongSort sort) => sort switch
        {
            SongSort.Title => string.IsNullOrWhiteSpace(song.Title),
            SongSort.Artist => string.IsNullOrWhiteSpace(song.Artist),
            SongSort.Charter => string.IsNullOrWhiteSpace(song.Charter),
            SongSort.Length => !(song.SongLengthSeconds > 0),
            SongSort.ReleaseDate => !(song.Year > 0),
            SongSort.MostDownloaded => !(song.Downloads > 0),
            SongSort.MostThanked => !(song.Thanks > 0),
            _ => string.IsNullOrEmpty(song.FileUpdated),
        };

        /// <summary>Song sections: "#" (digits, symbols, other scripts) first, then A to Z, so "#" is one section.</summary>
        private static int LetterRank(string title)
        {
            string letter = Sections.Letter(title);
            return letter == "#" ? 0 : letter[0] - 'A' + 1;
        }

        private static int Then(int first, Func<int> next) => first != 0 ? first : next();

        /// <summary>
        /// Case and accents ignored, then compared character by character: the same on every runtime (culture rules
        /// differ between YARG's Mono and .NET) and close to how Rhythmverse's database sorts (punctuation, then digits,
        /// then letters). Empty after everything else.
        /// </summary>
        public static int Text(string a, string b)
        {
            bool emptyA = string.IsNullOrWhiteSpace(a), emptyB = string.IsNullOrWhiteSpace(b);
            if (emptyA || emptyB) return emptyA == emptyB ? 0 : emptyA ? 1 : -1;
            return string.CompareOrdinal(Key(a), Key(b));
        }

        private static string Key(string text)
        {
            var sb = new System.Text.StringBuilder(text.Length);
            foreach (char c in text.Trim().Normalize(System.Text.NormalizationForm.FormD))
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToUpperInvariant(c));
            return sb.ToString();
        }
    }
}
