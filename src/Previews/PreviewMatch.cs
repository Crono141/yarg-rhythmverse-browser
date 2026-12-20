using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace YargSongBrowser.Previews
{
    /// <summary>A track a preview service offers for a song: who and what it is, and its preview audio's address.</summary>
    public sealed class PreviewTrack
    {
        public string Artist = "";
        public string Title = "";
        /// <summary>The bare title, without the version tag.</summary>
        public string ShortTitle = "";
        /// <summary>"(Live in Amsterdam 2022)", "(2019 Remaster)", or empty.</summary>
        public string Version = "";
        public string PreviewUrl = "";

        public override string ToString() => $"{Artist} - {Title}";
    }

    /// <summary>
    /// Picks the preview track that is the chart's song: same artist, same title, and the studio version when there is
    /// one (a remaster is fine; live, remix, instrumental, karaoke, acoustic, cover and demo versions are a last resort,
    /// unless the chart's own title says it's one of those). Without Unity, tested in <c>tests/</c>.
    /// </summary>
    public static class PreviewMatch
    {
        private static readonly string[] OtherVersions =
            { "live", "remix", "mix", "instrumental", "karaoke", "acoustic", "cover", "demo", "version", "edit", "session", "unplugged", "orchestral" };

        /// <summary>The best track for the chart's artist and title, or null when none is the same song.</summary>
        public static PreviewTrack Pick(IEnumerable<PreviewTrack> tracks, string artist, string title)
        {
            string wantArtist = Key(artist), wantTitle = Key(title);
            if (wantArtist.Length == 0 || wantTitle.Length == 0) return null;
            var chartWords = Words(title);

            PreviewTrack best = null;
            double bestScore = double.MinValue;
            int rank = 0;
            foreach (var track in tracks)
            {
                rank++;
                if (string.IsNullOrEmpty(track.PreviewUrl)) continue;

                string haveArtist = Key(track.Artist);
                double score;
                if (haveArtist == wantArtist) score = 4;
                else if (haveArtist.Length > 0 && (haveArtist.Contains(wantArtist) || wantArtist.Contains(haveArtist))) score = 2;
                else continue;

                string haveTitle = Key(track.ShortTitle.Length > 0 ? track.ShortTitle : track.Title);
                if (haveTitle == wantTitle) score += 4;
                else if (haveTitle.Length > 0 && (haveTitle.Contains(wantTitle) || wantTitle.Contains(haveTitle))) score += 1;
                else continue;

                // A different recording of the song: fine as a last resort, unless the chart is that kind of version too.
                var versionWords = Words(track.Version + " " + track.Title);
                if (OtherVersions.Any(w => versionWords.Contains(w) && !chartWords.Contains(w))) score -= 3;
                else if (OtherVersions.Any(w => versionWords.Contains(w) && chartWords.Contains(w))) score += 1; // the chart is that version too
                else if (versionWords.Contains("remaster") || versionWords.Contains("remastered")) score -= 0.5;

                score -= rank * 0.01; // the service's own relevance order breaks ties
                if (score > bestScore)
                {
                    bestScore = score;
                    best = track;
                }
            }
            return best;
        }

        /// <summary>
        /// For comparing names: no bracketed parts ("(WaveGroup)", "(Remastered)"), no "feat." part, accents and case
        /// ignored, "&amp;" as "and", and only letters and digits kept, so "800db cloud" and "800 db cloud" match.
        /// </summary>
        public static string Key(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            string s = Regex.Replace(text, @"\([^)]*\)|\[[^\]]*\]", " ");
            s = Regex.Replace(s, @"\s(feat\.?|ft\.?|featuring)\s.*$", " ", RegexOptions.IgnoreCase);
            s = s.Replace("&", " and ");
            var sb = new StringBuilder();
            foreach (char c in s.Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        /// <summary>
        /// The artist and title for a search: the bracketed parts dropped, since they're usually how a chart differs
        /// ("(2x Bass Pedal)", "(WaveGroup)").
        /// </summary>
        public static string Plain(string text) =>
            Regex.Replace(Regex.Replace(text ?? "", @"\([^)]*\)|\[[^\]]*\]", " "), @"\s+", " ").Trim();

        private static HashSet<string> Words(string text) =>
            new HashSet<string>(Regex.Split((text ?? "").ToLowerInvariant(), @"[^\p{L}\p{N}]+").Where(w => w.Length > 0));
    }
}
