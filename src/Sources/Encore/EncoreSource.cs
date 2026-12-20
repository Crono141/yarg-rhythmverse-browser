using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace YargSongBrowser.Sources.Encore
{
    /// <summary>
    /// Chorus Encore (enchor.us) as a song source: its search API, and each chart as one .sng file from its file
    /// server, which YARG reads as it is. Encore only lists its newest charts when browsing, and searches in its own
    /// order of relevance (the browser sorts them). Notes: docs/ENCORE.md.
    /// </summary>
    public sealed class EncoreSource : ISongSource, IDisposable
    {
        public const string SourceId = "encore";

        public EncoreClient Client { get; }
        private readonly HttpClient _files;
        private readonly Func<bool> _wantVideo;

        /// <param name="wantVideo">
        /// Asked at each download: true takes a chart's video background along (the site's own default), false the
        /// much smaller copy without it. Null means true.
        /// </param>
        public EncoreSource(ResponseCache cache = null, HttpMessageHandler handler = null, Func<bool> wantVideo = null)
        {
            Client = new EncoreClient(handler, cache);
            _files = handler != null ? new HttpClient(handler) : new HttpClient();
            _files.Timeout = Timeout.InfiniteTimeSpan; // big files; cancellation and the stall check end it instead
            _files.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", Rhythmverse.RhythmverseClient.DefaultUserAgent);
            _wantVideo = wantVideo ?? (() => true);
        }

        public string Id => SourceId;
        public string Name => "Chorus Encore";

        public Task<SongPage> SearchAsync(SearchQuery query, CancellationToken cancel = default) => Client.SearchAsync(query, cancel);

        /// <summary>Browsing lists the newest charts first; Encore has no other order.</summary>
        public bool CanBrowseBy(SongSort sort, bool descending) => sort == SongSort.Newest && descending;

        public Task<byte[]> GetAlbumArtAsync(SongFile song, CancellationToken cancel = default) => Client.GetAlbumArtAsync(song, cancel);

        /// <summary>The file a download takes: the copy without the video when the player doesn't want videos.</summary>
        public static string UrlFor(SongFile song, bool wantVideo) =>
            !wantVideo && song.NoVideoUrl.Length > 0 ? song.NoVideoUrl : song.DownloadUrl;

        public async Task DownloadAsync(SongFile song, string destination, IProgress<(long Bytes, long? Total)> progress, CancellationToken cancel)
        {
            string url = UrlFor(song, _wantVideo());
            if (!await FileFetch.TryFetchAsync(_files, url, EncoreParser.SiteUrl + "/", destination, progress, "Chorus Encore", cancel)
                    .ConfigureAwait(false))
                throw new IOException("Chorus Encore sent a web page instead of the song file.");
        }

        public void Dispose()
        {
            Client.Dispose();
            _files.Dispose();
        }
    }
}
