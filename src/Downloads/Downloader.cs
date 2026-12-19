using System;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using YargRhythmverseBrowser.Rhythmverse;

namespace YargRhythmverseBrowser.Downloads
{
    public interface IDownloader
    {
        /// <summary>Downloads the file to <paramref name="destination"/>, reporting (bytes so far, total or null).</summary>
        Task DownloadAsync(SongFile song, string destination, IProgress<(long Bytes, long? Total)> progress, CancellationToken cancel);
    }

    /// <summary>The file isn't hosted on Rhythmverse (e.g. Google Drive): it has to be opened in a browser for now.</summary>
    public sealed class ExternalFileException : Exception
    {
        public readonly string Url;
        public ExternalFileException(string url) : base("This song is hosted outside Rhythmverse: " + url) { Url = url; }
    }

    /// <summary>
    /// Fetches files from Rhythmverse. The API's <c>download_url</c> answers with the file itself (checked 2026-12-19:
    /// 200, application/octet-stream, the advertised size). If that's missing or answers with a web page, it falls back
    /// to the download page, which carries the real link in a <c>window.location = "..."</c> script (YARGLE's method),
    /// and waits out that page's short countdown. The server ignores Range requests, so a broken download restarts.
    /// </summary>
    public sealed class Downloader : IDownloader, IDisposable
    {
        private static readonly Regex LocationScript =
            new Regex(@"window\.location\s*=\s*[""']([^""']*(?:download_file|\.zip)[^""']*)[""']", RegexOptions.Compiled);

        private readonly HttpClient _http;

        public Downloader(HttpMessageHandler handler = null, string userAgent = RhythmverseClient.DefaultUserAgent)
        {
            _http = handler != null ? new HttpClient(handler) : new HttpClient();
            _http.Timeout = Timeout.InfiniteTimeSpan; // big files; cancellation and the stall check below end it instead
            _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", userAgent);
        }

        public async Task DownloadAsync(SongFile song, string destination, IProgress<(long Bytes, long? Total)> progress, CancellationToken cancel)
        {
            if (song.IsExternal) throw new ExternalFileException(song.ExternalUrl);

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

        /// <returns>False if the answer was a web page rather than a file.</returns>
        private async Task<bool> TryFetchAsync(string url, string referer, string destination, IProgress<(long, long?)> progress, CancellationToken cancel)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, url))
            {
                if (!string.IsNullOrEmpty(referer)) request.Headers.Referrer = new Uri(referer);
                using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                        throw new IOException($"Rhythmverse answered HTTP {(int) response.StatusCode} {response.ReasonPhrase}.");
                    string type = response.Content.Headers.ContentType?.MediaType ?? "";
                    if (type.StartsWith("text/html", StringComparison.OrdinalIgnoreCase)) return false;

                    long? total = response.Content.Headers.ContentLength;
                    string part = destination + ".part";
                    using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var output = File.Create(part))
                    {
                        var buffer = new byte[81920];
                        long bytes = 0;
                        var lastReport = DateTime.MinValue;
                        while (true)
                        {
                            int read = await ReadWithStallCheckAsync(input, buffer, cancel).ConfigureAwait(false);
                            if (read == 0) break;
                            await output.WriteAsync(buffer, 0, read, cancel).ConfigureAwait(false);
                            bytes += read;
                            if ((DateTime.UtcNow - lastReport).TotalMilliseconds >= 100)
                            {
                                lastReport = DateTime.UtcNow;
                                progress?.Report((bytes, total));
                            }
                        }
                        progress?.Report((bytes, total));
                        if (total.HasValue && bytes != total.Value)
                            throw new IOException($"The download stopped early ({bytes} of {total.Value} bytes).");
                    }
                    if (File.Exists(destination)) File.Delete(destination);
                    File.Move(part, destination);
                    return true;
                }
            }
        }

        /// <summary>A read that gives up when no data arrives for 60 seconds, so a dead connection doesn't hang forever.</summary>
        private static async Task<int> ReadWithStallCheckAsync(Stream input, byte[] buffer, CancellationToken cancel)
        {
            using (var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                stall.CancelAfter(TimeSpan.FromSeconds(60));
                try
                {
                    return await input.ReadAsync(buffer, 0, buffer.Length, stall.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
                {
                    throw new IOException("The download stalled (no data for a minute).");
                }
            }
        }

        public void Dispose() => _http.Dispose();
    }
}
