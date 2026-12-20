using System;
using System.Collections.Generic;

namespace YargSongBrowser.Sources
{
    /// <summary>
    /// One downloadable chart file from a song source (a song can have several, one per charter or format). Each
    /// source fills in what it knows; missing values are empty strings or null, so nothing here is guaranteed.
    /// </summary>
    public sealed class SongFile
    {
        /// <summary>Which source it came from: an <see cref="ISongSource.Id"/>, e.g. "rhythmverse".</summary>
        public string Source = "";

        /// <summary>The file's id at its source. Every SongFile has one.</summary>
        public string FileId = "";

        /// <summary>Unique across sources: "source:fileid".</summary>
        public string Key => Source + ":" + FileId;
        public long? SongId;

        public string Title = "", Artist = "", Album = "", Genre = "", Subgenre = "";
        public long? Year;
        public long? SongLengthSeconds;
        /// <summary>Absolute URL, or empty.</summary>
        public string AlbumArtUrl = "";

        /// <summary>Who charted it: the file's <c>charter</c>, else its <c>author</c>.</summary>
        public string Charter = "";
        /// <summary>The source's format code, e.g. on Rhythmverse <c>rb3xbox</c> (a Rock Band CON) or <c>ch</c> (Clone Hero).</summary>
        public string GameFormat = "";

        /// <summary>
        /// A Rock Band CON, the only kind of file that can carry encrypted audio (which YARG can't play). Used to rank
        /// other formats first. Null when the source doesn't say.
        /// </summary>
        public bool? IsCon;
        public string GameSource = "";
        /// <summary>Where the chart comes from, as the source names it (Rhythmverse's <c>source</c>, e.g. <c>activision</c>); often empty for customs.</summary>
        public string Origin = "";
        /// <summary>Content rating code as the source gives it: on Rhythmverse <c>ff</c>, <c>sr</c>, <c>m</c> or <c>nr</c>; empty if none.</summary>
        public string Rating = "";
        public long? SizeBytes;
        public long? Downloads;
        /// <summary>Players' thanks (likes) for this chart file: the source's closest thing to a quality rating.</summary>
        public long? Thanks;
        /// <summary>True when every charted part has Easy to Expert, false when some part is Expert only; null if unknown.</summary>
        public bool? AllDifficulties;
        /// <summary>The audio, in the source's words: on Rhythmverse <c>full</c> (multitrack), <c>partial</c>, <c>single</c> or <c>karaoke</c>.</summary>
        public string AudioType = "";
        /// <summary>How many other charts of the same song the source has; null if it doesn't say.</summary>
        public long? OtherCharts;
        public string Uploader = "";
        /// <summary>When this version was uploaded, as the source writes it (e.g. <c>2026-12-01 18:22:05</c>).</summary>
        public string Uploaded = "";
        /// <summary>When the file was last changed, for update detection (Phase 5).</summary>
        public string FileUpdated = "";
        public string FileName = "";

        /// <summary>The source's hashes of the downloaded file, for "already installed" checks.</summary>
        public string GameFileHash = "", GameplayFileHash = "";

        /// <summary>The song's page at its source, to credit and link the charter.</summary>
        public string DetailUrl = "";
        /// <summary>The source's download page for this file, if it has one.</summary>
        public string DownloadPageUrl = "";
        /// <summary>A direct download URL, absolute, or empty.</summary>
        public string DownloadUrl = "";
        /// <summary>The chart has a video background (Chorus Encore says so; others don't).</summary>
        public bool HasVideo;
        /// <summary>For a chart with a video: the same chart without it, much smaller. Empty if there's none.</summary>
        public string NoVideoUrl = "";
        /// <summary>Set when the file is hosted somewhere else (e.g. Google Drive) than its source.</summary>
        public string ExternalUrl = "";

        /// <summary>
        /// Per-instrument difficulty of this chart file, keyed by instrument (guitar, bass, drums, vocals, keys and
        /// others, in the source's own names). -1 means not charted; higher is harder.
        /// </summary>
        public Dictionary<string, int> Difficulties = new Dictionary<string, int>(StringComparer.Ordinal);

        public bool IsExternal => ExternalUrl.Length > 0;

        /// <summary>
        /// Official DLC that can only be had from a store (Xbox Marketplace...) or not at all: nothing to download. The
        /// browser hides these (Crono141, 2026-12-20).
        /// </summary>
        public bool StoreOnly;

        public int? Difficulty(string instrument) =>
            Difficulties.TryGetValue(instrument, out int value) ? value : (int?) null;

        public override string ToString() => $"{Artist} - {Title} [{Charter}] ({Source} {GameFormat}, {FileId})";
    }

    /// <summary>One page of results.</summary>
    public sealed class SongPage
    {
        public List<SongFile> Songs = new List<SongFile>();
        /// <summary>All YARG-compatible files at the source.</summary>
        public long TotalAvailable;
        /// <summary>How many match the search and filters.</summary>
        public long TotalFiltered;
        public long Returned;
        public int Page;
        public int Records;

        /// <summary>Whether a next page exists (for loading more as the selection nears the end of the list).</summary>
        public bool HasMore => (long) Page * Records < TotalFiltered;
    }

    /// <summary>
    /// How results are ordered, server-side. Each source maps these to its own; not every source supports all of them.
    /// The names follow YARG's own sort options where there is one (Song, Artist, Charter, Duration, Year, Date Added).
    /// New values go at the end: the plugin's config stores them by name, older builds by number.
    /// </summary>
    public enum SongSort
    {
        /// <summary>Last updated at the source (YARG: Date Added).</summary>
        Newest,
        MostDownloaded,
        /// <summary>Song title (YARG: Song).</summary>
        Title,
        Artist,
        Charter,
        /// <summary>Song length (YARG: Duration).</summary>
        Length,
        /// <summary>The song's release date (YARG: Year).</summary>
        ReleaseDate,
        /// <summary>
        /// Players' thanks for the chart. No source sorts by it server-side, so it only makes sense when the whole
        /// result is loaded: the browser offers it for searches only, and asks the source for Most Downloaded.
        /// </summary>
        MostThanked,
    }

    public static class SongSorts
    {
        /// <summary>The direction a sort runs in unless the player flips it: text A-Z and short to long; dates and downloads newest and most first.</summary>
        public static bool DefaultDescending(SongSort sort) =>
            sort == SongSort.Newest || sort == SongSort.MostDownloaded || sort == SongSort.ReleaseDate || sort == SongSort.MostThanked;
    }

    /// <summary>A browse or search request. Only ever sent because the player asked for it.</summary>
    public sealed class SearchQuery
    {
        /// <summary>Free text; empty browses. A source may need a minimum length to search (Rhythmverse: 3).</summary>
        public string Text = "";
        public int Page = 1;
        /// <summary>Results per page; each source clamps it to what it allows (Rhythmverse: 1 to 100).</summary>
        public int Records = 25;
        public SongSort Sort = SongSort.Newest;
        /// <summary>Null for the sort's usual direction (<see cref="SongSorts.DefaultDescending"/>).</summary>
        public bool? Descending;

        public bool IsDescending => Descending ?? SongSorts.DefaultDescending(Sort);

        /// <summary>
        /// Filters in the source's own codes, e.g. on Rhythmverse <c>instrument → [drums]</c>, <c>genre → [metal]</c>.
        /// Each source documents which keys it accepts.
        /// </summary>
        public Dictionary<string, List<string>> Filters = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        public SearchQuery Filter(string key, params string[] values)
        {
            Filters[key] = new List<string>(values);
            return this;
        }
    }

    /// <summary>A song source couldn't answer: unreachable, an error status, a web page instead of data, or broken data.</summary>
    public sealed class SourceException : Exception
    {
        public SourceException(string message, Exception inner = null) : base(message, inner) { }
    }
}
