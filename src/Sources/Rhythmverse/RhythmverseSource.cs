using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace YargSongBrowser.Sources.Rhythmverse
{
    /// <summary>
    /// Rhythmverse (rhythmverse.co) as a song source: its website API for search (<see cref="RhythmverseClient"/>) and
    /// its download links (<see cref="RhythmverseDownloader"/>). Notes on the site's API: docs/RHYTHMVERSE.md.
    /// </summary>
    public sealed class RhythmverseSource : ISongSource, IDisposable
    {
        public const string SourceId = "rhythmverse";

        public RhythmverseClient Client { get; }
        private readonly RhythmverseDownloader _downloader;

        public RhythmverseSource(ResponseCache cache = null, HttpMessageHandler handler = null)
        {
            Client = new RhythmverseClient(handler, cache);
            _downloader = new RhythmverseDownloader(handler);
        }

        public string Id => SourceId;
        public string Name => "Rhythmverse";

        public Task<SongPage> SearchAsync(SearchQuery query, CancellationToken cancel = default) => Client.SearchAsync(query, cancel);

        public bool CanBrowseBy(SongSort sort, bool descending) => sort != SongSort.MostThanked;

        public Task<byte[]> GetAlbumArtAsync(SongFile song, CancellationToken cancel = default) => Client.GetAlbumArtAsync(song, cancel);

        public Task DownloadAsync(SongFile song, string destination, IProgress<(long Bytes, long? Total)> progress, CancellationToken cancel) =>
            _downloader.DownloadAsync(song, destination, progress, cancel);

        public void Dispose()
        {
            Client.Dispose();
            _downloader.Dispose();
        }
    }
}
