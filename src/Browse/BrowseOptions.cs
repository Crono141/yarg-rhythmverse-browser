using System;
using System.Collections.Generic;
using System.Linq;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Browse
{
    /// <summary>
    /// The parts filter: the set of parts a song must have charted, chosen one by one (Crono141, 2026-12-19). Several
    /// instruments mean all of them (checked live on Rhythmverse: <c>instrument[]=guitar&amp;instrument[]=bass</c> only
    /// returns files with both). Stored in the config as a comma list of the source's codes, e.g.
    /// <c>guitar,bass,drums,vocals</c>; empty means any song.
    /// </summary>
    public static class BrowseOptions
    {
        /// <summary>The default: guitar, bass, drums and vocals.</summary>
        public const string FullBand = "guitar,bass,drums,vocals";

        /// <summary>The parts offered, in display order: (source filter code, label). Codes are Rhythmverse's.</summary>
        public static readonly IReadOnlyList<(string Code, string Label)> Parts = new[]
        {
            ("guitar", "Guitar"),
            ("bass", "Bass"),
            ("drums", "Drums"),
            ("vocals", "Vocals"),
            ("keys", "Keys"),
            ("proguitar", "Pro Guitar"),
            ("probass", "Pro Bass"),
            ("prokeys", "Pro Keys"),
        };

        /// <summary>The chosen parts from the config, known codes only, in display order. Reads the older single-choice ids too.</summary>
        public static string[] ParseParts(string config)
        {
            string value = (config ?? "").Trim().ToLowerInvariant();
            value = value switch
            {
                "fullband" => FullBand,
                "fullband+keys" => FullBand + ",keys",
                "any" => "",
                _ => value,
            };
            var chosen = new HashSet<string>(value.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries));
            return Parts.Where(p => chosen.Contains(p.Code)).Select(p => p.Code).ToArray();
        }

        public static string FormatParts(IEnumerable<string> codes)
        {
            var chosen = new HashSet<string>(codes ?? Array.Empty<string>());
            return string.Join(",", Parts.Where(p => chosen.Contains(p.Code)).Select(p => p.Code));
        }

        /// <summary>"Full Band", "Full Band + Keys", "Any Parts", or the parts joined: "Guitar + Bass".</summary>
        public static string PartsLabel(string config)
        {
            var codes = ParseParts(config);
            string joined = string.Join(",", codes);
            if (codes.Length == 0) return "Any Parts";
            if (joined == FullBand) return "Full Band";
            if (joined == FullBand + ",keys") return "Full Band + Keys";
            return string.Join(" + ", Parts.Where(p => codes.Contains(p.Code)).Select(p => p.Label));
        }

        /// <summary>
        /// <see cref="PartsLabel"/> short enough for a popup entry (about 24 letters fit, with "Parts: "): a long mix of
        /// parts becomes "4 Parts".
        /// </summary>
        public static string PartsShort(string config)
        {
            string label = PartsLabel(config);
            return label.Length <= 16 ? label : $"{ParseParts(config).Length} Parts";
        }

        /// <summary>Adds the part if it's missing, removes it if it's there.</summary>
        public static string TogglePart(string config, string code)
        {
            var codes = new List<string>(ParseParts(config));
            if (!codes.Remove(code)) codes.Add(code);
            return FormatParts(codes);
        }

        /// <summary>The quick keys switch (Yellow): keys added to or removed from whatever parts are chosen.</summary>
        public static string ToggleKeys(string config) => TogglePart(config, "keys");

        /// <summary>The one part whose difficulty matters most for the rows, or null when several or none are chosen.</summary>
        public static string SinglePart(string config)
        {
            var codes = ParseParts(config);
            return codes.Length == 1 ? codes[0] : null;
        }

        public static void ApplyParts(SearchQuery query, string config)
        {
            var codes = ParseParts(config);
            if (codes.Length > 0) query.Filter("instrument", codes);
            else query.Filters.Remove("instrument");
        }

        /// <summary>
        /// The sorts, labelled in the music library's own words (YARG's <c>SortAttribute</c> names; Most Downloaded
        /// has no YARG equivalent). All are done by the song source, so paging stays one request at a time.
        /// </summary>
        public static readonly IReadOnlyList<(SongSort Sort, string Label)> Sorts = new[]
        {
            (SongSort.MostDownloaded, "Most Downloaded"),
            (SongSort.Newest, "Date Added"),
            (SongSort.Title, "Song"),
            (SongSort.Artist, "Artist"),
            (SongSort.Charter, "Charter"),
            (SongSort.Length, "Duration"),
            (SongSort.ReleaseDate, "Year"),
            (SongSort.MostThanked, "Most Thanked"),
        };

        /// <summary>
        /// Whether a sort can be offered. A search is sorted by the browser, so anything goes. Browsing is paged in the
        /// store's own order, so only what <paramref name="store"/> can do itself (Chorus Encore: newest only); Most
        /// Thanked never, as no store sorts by it.
        /// </summary>
        public static bool SortAvailable(SongSort sort, bool searching, ISongSource store = null) =>
            searching || (sort != SongSort.MostThanked && (store == null || store.CanBrowseBy(sort, SongSorts.DefaultDescending(sort))));

        /// <summary>Whether Reverse Order can be offered: always for a search, while browsing only where the store can.</summary>
        public static bool ReverseAvailable(SongSort sort, bool searching, ISongSource store = null) =>
            searching || store == null || store.CanBrowseBy(sort, !SongSorts.DefaultDescending(sort));

        /// <summary>
        /// The sort to use: one the store can't browse by falls back to Most Downloaded, the nearest a server can do,
        /// or to Date Added where even that isn't possible. The player's choice stays saved for the next search.
        /// </summary>
        public static SongSort EffectiveSort(SongSort sort, bool searching, ISongSource store = null)
        {
            if (SortAvailable(sort, searching, store)) return sort;
            return SortAvailable(SongSort.MostDownloaded, searching, store) ? SongSort.MostDownloaded : SongSort.Newest;
        }

        /// <summary>
        /// Results per request: a search asks for up to 100 at once (the source's maximum), so its whole result is
        /// usually loaded and sorted in one go; browsing asks for <paramref name="browsePageSize"/>.
        /// </summary>
        public static int PageSizeFor(string text, int browsePageSize) =>
            string.IsNullOrWhiteSpace(text) ? browsePageSize : 100;

        /// <summary>Which way a sort runs, in words for the header and the Sort By popup ("A-Z", "Longest First"...).</summary>
        public static string Direction(SongSort sort, bool descending) => sort switch
        {
            SongSort.Title or SongSort.Artist or SongSort.Charter => descending ? "Z-A" : "A-Z",
            SongSort.Length => descending ? "Longest First" : "Shortest First",
            SongSort.ReleaseDate or SongSort.Newest => descending ? "Newest First" : "Oldest First",
            _ => descending ? "Most First" : "Fewest First",
        };

        public static int SortIndex(SongSort sort) => Math.Max(0, Sorts.ToList().FindIndex(s => s.Sort == sort));

        /// <summary>A query for the current choices; text shorter than the source's minimum browses instead.</summary>
        /// <param name="reverse">Run the sort the other way from its usual direction (Z-A, longest first, oldest first...).</param>
        /// <param name="store">The store asked, for what it can browse by; null assumes it can do every sort.</param>
        public static SearchQuery Query(string text, SongSort sort, string partsConfig, int records, bool reverse = false, ISongSource store = null)
        {
            string trimmed = (text ?? "").Trim();
            bool searching = trimmed.Length > 0;
            var effective = EffectiveSort(sort, searching, store);
            var query = new SearchQuery { Text = trimmed, Sort = effective, Records = records };
            if (reverse && ReverseAvailable(effective, searching, store)) query.Descending = !SongSorts.DefaultDescending(effective);
            ApplyParts(query, partsConfig);
            return query;
        }
    }
}
