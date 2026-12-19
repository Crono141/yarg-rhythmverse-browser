using System;
using System.Collections.Generic;

namespace YargRhythmverseBrowser.Rhythmverse
{
    /// <summary>
    /// One chart file on Rhythmverse (a song can have several, one per charter or format). Flattened from the API's
    /// <c>{ data, file }</c> pair: <c>data</c> is the song, <c>file</c> the chart file. Missing values are empty
    /// strings or null; the API's records are inconsistent, so nothing here is guaranteed to be filled in.
    /// </summary>
    public sealed class SongFile
    {
        /// <summary>The chart file's id (32 hex characters). Every SongFile has one; rows without it are dropped.</summary>
        public string FileId = "";
        public long? SongId;

        public string Title = "", Artist = "", Album = "", Genre = "", Subgenre = "";
        public long? Year;
        public long? SongLengthSeconds;
        /// <summary>Absolute URL, or empty.</summary>
        public string AlbumArtUrl = "";

        /// <summary>Who charted it: the file's <c>charter</c>, else its <c>author</c>.</summary>
        public string Charter = "";
        /// <summary><c>rb3xbox</c> (a Rock Band CON), <c>ch</c> (Clone Hero zip/7z), <c>rv</c> (Rhythmverse zip), or other.</summary>
        public string GameFormat = "";
        public string GameSource = "";
        public long? SizeBytes;
        public long? Downloads;
        public string Uploader = "";
        /// <summary>When this version was uploaded, as Rhythmverse writes it (e.g. <c>2026-12-01 18:22:05</c>).</summary>
        public string Uploaded = "";
        /// <summary>When the file was last changed, for update detection (Phase 5).</summary>
        public string FileUpdated = "";
        public string FileName = "";

        /// <summary>Rhythmverse's hashes of the downloaded file, for "already installed" checks.</summary>
        public string GameFileHash = "", GameplayFileHash = "";

        /// <summary>The song's page on Rhythmverse, to credit and link the charter.</summary>
        public string DetailUrl = "";
        /// <summary>Rhythmverse's download page for this file.</summary>
        public string DownloadPageUrl = "";
        /// <summary>The file's direct <c>download_url</c> from the API, absolute, or empty.</summary>
        public string DownloadUrl = "";
        /// <summary>Set when the file is hosted elsewhere (e.g. Google Drive) instead of on Rhythmverse.</summary>
        public string ExternalUrl = "";

        /// <summary>
        /// Per-instrument difficulty from the chart file (not the song, whose values cover all its versions), keyed
        /// by the API's names without the <c>diff_</c> prefix: guitar, bass, drums, vocals, keys and others.
        /// -1 means not charted. The dictionary endpoint has the labels for the other values.
        /// </summary>
        public Dictionary<string, int> Difficulties = new Dictionary<string, int>(StringComparer.Ordinal);

        public bool IsExternal => ExternalUrl.Length > 0;

        public int? Difficulty(string instrument) =>
            Difficulties.TryGetValue(instrument, out int value) ? value : (int?) null;

        public override string ToString() => $"{Artist} - {Title} [{Charter}] ({GameFormat}, {FileId})";
    }

    /// <summary>One page of results.</summary>
    public sealed class SongPage
    {
        public List<SongFile> Songs = new List<SongFile>();
        /// <summary>All YARG-compatible files on Rhythmverse.</summary>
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
    /// Sort fields the list and search endpoints honor (checked live on 2026-12-19). <c>title</c> and <c>artist</c> are
    /// ignored (same unsorted order as each other), and <c>artist_s</c> changes the order but not alphabetically, so
    /// sorting by artist or title has to happen on our side, within the results fetched. See docs/RHYTHMVERSE.md.
    /// </summary>
    public static class SortBy
    {
        public const string Updated = "update_date";
        public const string Downloads = "downloads";
    }

    /// <summary>A browse or search request. Only ever sent because the player asked for it.</summary>
    public sealed class SearchQuery
    {
        /// <summary>Free text. Fewer than 3 characters browses instead (the search endpoint requires 3).</summary>
        public string Text = "";
        public int Page = 1;
        /// <summary>1 to 100.</summary>
        public int Records = 25;
        public string SortBy = Rhythmverse.SortBy.Updated;
        public bool Descending = true;

        /// <summary>
        /// Filters as Rhythmverse's own codes, e.g. <c>instrument → [drums]</c>, <c>genre → [metal]</c>,
        /// <c>author → [yaniv297]</c>. A single value is sent as <c>key=value</c>, several as <c>key[]=value</c>.
        /// Confirmed to work: genre, instrument, author. Other keys from the dictionary need checking first.
        /// </summary>
        public Dictionary<string, List<string>> Filters = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        public SearchQuery Filter(string key, params string[] values)
        {
            Filters[key] = new List<string>(values);
            return this;
        }
    }

    /// <summary>Rhythmverse answered, but not with what was asked for (an error status, an HTML page, or broken JSON).</summary>
    public sealed class RhythmverseException : Exception
    {
        public RhythmverseException(string message, Exception inner = null) : base(message, inner) { }
    }
}
