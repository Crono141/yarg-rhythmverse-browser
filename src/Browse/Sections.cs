using System;
using System.Globalization;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Browse
{
    /// <summary>
    /// The section header a song falls under for the current sort, as in YARG's music library: the first letter for
    /// Song, Artist and Charter, the year for Year, YARG's own length bands for Duration, and so on. The source sorts,
    /// so sections arrive in order page by page and a header is drawn wherever the section changes.
    /// </summary>
    public static class Sections
    {
        /// <summary>The header text for <paramref name="song"/>; null when the sort has no sections.</summary>
        public static string For(SongFile song, SongSort sort) => sort switch
        {
            SongSort.Title => Letter(song.Title),
            SongSort.Artist => Letter(song.Artist),
            SongSort.Charter => Letter(song.Charter),
            SongSort.ReleaseDate => song.Year is long year && year > 0 ? year.ToString(CultureInfo.InvariantCulture) : "Unknown Year",
            SongSort.Length => LengthBand(song.SongLengthSeconds),
            SongSort.Newest => Month(song.FileUpdated),
            SongSort.MostDownloaded => DownloadBand(song.Downloads),
            _ => null,
        };

        /// <summary>A-Z by the first letter (accents removed); "#" for digits, symbols and other scripts.</summary>
        public static string Letter(string text)
        {
            if (string.IsNullOrEmpty(text)) return "#";
            foreach (char c in text.Normalize(System.Text.NormalizationForm.FormD))
            {
                if (char.IsWhiteSpace(c) || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                char upper = char.ToUpperInvariant(c);
                return upper >= 'A' && upper <= 'Z' ? upper.ToString() : "#";
            }
            return "#";
        }

        /// <summary>YARG's Duration bands (Menu.Filters.Length): under 3, 3-5, 5-7 and over 7 minutes.</summary>
        public static string LengthBand(long? seconds) => seconds switch
        {
            null or <= 0 => "Unknown Length",
            < 180 => "Short (Under 3 Min)",
            < 300 => "Medium (3-5 Min)",
            < 420 => "Long (5-7 Min)",
            _ => "Epic (Over 7 Min)",
        };

        /// <summary>"December 2026" from a source timestamp such as <c>2026-12-01 18:22:05</c>.</summary>
        public static string Month(string timestamp)
        {
            if (DateTime.TryParse(timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
                return date.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
            return "Unknown Date";
        }

        public static string DownloadBand(long? downloads) => downloads switch
        {
            >= 10000 => "10,000+ Downloads",
            >= 5000 => "5,000+ Downloads",
            >= 1000 => "1,000+ Downloads",
            >= 500 => "500+ Downloads",
            >= 100 => "100+ Downloads",
            _ => "Under 100 Downloads",
        };
    }
}
