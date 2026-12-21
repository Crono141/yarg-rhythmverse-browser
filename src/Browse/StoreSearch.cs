using System;
using System.Collections.Generic;
using System.Linq;

namespace YargSongBrowser.Browse
{
    /// <summary>
    /// What to search the stores for, from a Quickplay search (the "Search Stores for ..." row, Crono141, 2026-12-21).
    /// YARG writes a search as clauses separated by ';': plain words, or filters like <c>artist:"Iron Maiden"</c>
    /// (clicking an artist or a source icon makes one). Filters such as source, year, genre or an instrument mean nothing
    /// to a store. Rhythmverse matches its text against the artist or the title, not both together ("Muse Knights of
    /// Cydonia" finds nothing there; "Knights of Cydonia" finds 10), so the stores get one thing: the words the player
    /// typed, else a title filter's value, else an artist's, else an album's.
    /// </summary>
    public static class StoreSearch
    {
        /// <summary>Filters whose value names the song, best first: one of them is used when nothing was typed.</summary>
        private static readonly string[] NameFilters = { "name", "title", "artist", "album" };

        /// <summary>
        /// YARG's other filters (its SortAttribute names that search accepts, and the instruments), left out. A clause
        /// with another word before a colon ("Re: Stacks") is plain text, as YARG treats it.
        /// </summary>
        private static readonly HashSet<string> OtherFilters = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "source", "charter", "year", "genre", "subgenre", "folder", "aggregatedrums", "playlist", "songlength",
            "dateadded", "playable",
            "fivefretguitar", "fivefretbass", "fivefretrhythm", "fivefretcoopguitar", "keys",
            "sixfretguitar", "sixfretbass", "sixfretrhythm", "sixfretcoopguitar",
            "fourlanedrums", "prodrums", "fivelanedrums", "elitedrums",
            "proguitar_17fret", "proguitar_22fret", "probass_17fret", "probass_22fret", "prokeys",
            "vocals", "harmony", "band",
        };

        /// <summary>The words to search the stores for, or an empty string when there are none (a filter-only search).</summary>
        public static string FromLibraryQuery(string query)
        {
            var typed = new List<string>();
            var named = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in (query ?? "").Split(';'))
            {
                string clause = raw.Trim();
                if (clause.Length == 0) continue;
                int colon = clause.IndexOf(':');
                if (colon > 0)
                {
                    string filter = clause.Substring(0, colon).Trim();
                    string value = Unquote(clause.Substring(colon + 1));
                    if (NameFilters.Any(f => string.Equals(f, filter, StringComparison.OrdinalIgnoreCase)))
                    {
                        if (value.Length > 0 && !named.ContainsKey(filter)) named[filter] = value;
                        continue;
                    }
                    if (OtherFilters.Contains(filter)) continue;
                }
                typed.Add(Unquote(clause));
            }
            string words = string.Join(" ", typed.Where(w => w.Length > 0)).Trim();
            if (words.Length > 0) return words;
            foreach (string filter in NameFilters)
                if (named.TryGetValue(filter, out string value)) return value;
            return "";
        }

        /// <summary>
        /// What Find Other Charts searches for: the song's title (the stores match the title or the artist, not both
        /// together); the artist too only when the title is too short to search on its own (3 letters).
        /// </summary>
        public static string ForOtherCharts(string artist, string title)
        {
            string t = (title ?? "").Trim();
            if (t.Length >= 3) return t;
            return ((artist ?? "").Trim() + " " + t).Trim();
        }

        private static string Unquote(string text)
        {
            string t = text.Trim();
            if (t.Length >= 2 && t[0] == '"' && t[t.Length - 1] == '"') t = t.Substring(1, t.Length - 2).Trim();
            return t;
        }
    }
}
