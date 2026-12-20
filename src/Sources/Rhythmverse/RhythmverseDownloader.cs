using System;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Sources.Rhythmverse
{
    /// <summary>
    /// Fetches files from Rhythmverse (the website). The API's <c>download_url</c> answers with the file itself (checked 2026-12-19:
    /// 200, application/octet-stream, the advertised size). If that's missing or answers with a web page, it falls back
    /// to the download page, which carries the real link in a <c>window.location = "..."</c> script (YARGLE's method),
    /// and waits out that page's short countdown. The server ignores Range requests, so a broken download restarts.
    /// </summary>
    public sealed class RhythmverseDownloader : IDownloader, IDisposable
    {
        private static readonly Regex LocationScript =
            new Regex(@"window\.location\s*=\s*[""']([^""']*(?:download_file|\.zip)[^""']*)[""']", RegexOptions.Compiled);

        private readonly HttpClient _http;
        private readonly FileHosts.HostedDownloader _hosted;

        public RhythmverseDownloader(HttpMessageHandler handler = null, string userAgent = RhythmverseClient.DefaultUserAgent)
        {
            _http = handler != null ? new HttpClient(handler) : new HttpClient();
            _http.Timeout = Timeout.InfiniteTimeSpan; // big files; cancellation and the stall check below end it instead
            _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", userAgent);
            _hosted = new FileHosts.HostedDownloader(handler, userAgent);
        }

        public async Task DownloadAsync(SongFile song, string destination, IProgress<(long Bytes, long? Total)> progress, CancellationToken cancel)
        {
            if (song.IsExternal)
            {
                // Community charts on Google Drive or Dropbox: fetched from there. Anything else opens in the browser.
                await _hosted.DownloadAsync(song.ExternalUrl, song.Title, destination, progress, cancel).ConfigureAwait(false);
                return;
            }

            string url = song.DownloadUrl;
            string referer = song.DownloadPageUrl;
            if (url.Length == 0) url = await ResolveFromPageAsync(song, cancel).ConfigureAwait(false);

            if (!await TryFetchAsync(url, referer, destination, progress, cancel).ConfigureAwait(false))
            {
                // A page instead of the file: go through the download page, like a browser would.
                url = await ResolveFromPageAsync(song, cancel).ConfigureAwait(false);
                if (!await TryFetchAsync(url, referer, destination, progress, cancel).ConfigureAwait(false))
                    throw new IOException("Rhythmverse sent a web page instead of the song file.");
            }
        }

        private async Task<string> ResolveFromPageAsync(SongFile song, CancellationToken cancel)
        {
            string html = await _http.GetStringAsync(song.DownloadPageUrl).ConfigureAwait(false);
            var match = LocationScript.Match(html);
            if (!match.Success) throw new IOException("Couldn't find the download link on Rhythmverse's download page.");
            await Task.Delay(1500, cancel).ConfigureAwait(false); // the page's own countdown: be a polite client
            return RhythmverseParser.Absolutize(match.Groups[1].Value.Replace("\\/", "/"));
        }

        private Task<bool> TryFetchAsync(string url, string referer, string destination, IProgress<(long, long?)> progress, CancellationToken cancel) =>
            FileFetch.TryFetchAsync(_http, url, referer, destination, progress, "Rhythmverse", cancel);

        public void Dispose()
        {
            _http.Dispose();
            _hosted.Dispose();
        }
    }
}
