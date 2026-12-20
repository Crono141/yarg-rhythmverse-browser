using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace YargSongBrowser.Sources
{
    /// <summary>Downloads a song file to a path, reporting (bytes so far, total or null).</summary>
    public interface IDownloader
    {
        Task DownloadAsync(SongFile song, string destination, IProgress<(long Bytes, long? Total)> progress, CancellationToken cancel);
    }

    /// <summary>
    /// A place songs come from: Rhythmverse and Chorus Encore. A source searches and downloads; the
    /// rest (queue, installer, library) is the same for all of them. Only ever called because the player asked.
    /// </summary>
    public interface ISongSource : IDownloader
    {
        /// <summary>A short, stable id stored with every downloaded song, e.g. "rhythmverse".</summary>
        string Id { get; }

        /// <summary>The name shown to the player and in credits, e.g. "Rhythmverse".</summary>
        string Name { get; }

        Task<SongPage> SearchAsync(SearchQuery query, CancellationToken cancel = default);

        /// <summary>
        /// Whether browsing (no search text) can be ordered this way, in this direction, by the source itself. Searches
        /// are sorted by the browser, so any sort works there.
        /// </summary>
        bool CanBrowseBy(SongSort sort, bool descending);

        /// <summary>
        /// The song's album art as image bytes (PNG or JPEG), or null if it has none. Only for the song the player has
        /// selected; sources cache it.
        /// </summary>
        Task<byte[]> GetAlbumArtAsync(SongFile song, CancellationToken cancel = default);
    }

    /// <summary>The file isn't hosted by its source (e.g. Google Drive): for now it has to be opened in a browser.</summary>
    public sealed class ExternalFileException : Exception
    {
        public readonly string Url;
        public ExternalFileException(string url) : base("This song is hosted somewhere else: " + url) { Url = url; }
    }

    /// <summary>The sources the plugin knows, and routing each download to the source its song came from.</summary>
    public sealed class SourceRegistry : IDownloader
    {
        private readonly Dictionary<string, ISongSource> _sources = new Dictionary<string, ISongSource>(StringComparer.Ordinal);
        private readonly List<ISongSource> _ordered = new List<ISongSource>();

        public SourceRegistry(params ISongSource[] sources)
        {
            foreach (var source in sources)
            {
                if (_sources.ContainsKey(source.Id)) continue;
                _sources[source.Id] = source;
                _ordered.Add(source);
            }
        }

        /// <summary>Every source, in the order given (the order stores are listed and searched in).</summary>
        public IReadOnlyList<ISongSource> All => _ordered;

        public ISongSource Get(string id) => _sources.TryGetValue(id ?? "", out var source) ? source : null;

        public Task DownloadAsync(SongFile song, string destination, IProgress<(long Bytes, long? Total)> progress, CancellationToken cancel)
        {
            var source = Get(song.Source) ?? throw new SourceException($"No source called \"{song.Source}\" is installed.");
            return source.DownloadAsync(song, destination, progress, cancel);
        }
    }
}
