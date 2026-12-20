using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace YargSongBrowser.Sources
{
    /// <summary>
    /// Downloads one URL to a file, for every source: streamed to <c>destination.part</c> with progress, a check that
    /// nothing stalls for a minute and that the advertised size arrived, then moved into place.
    /// </summary>
    public static class FileFetch
    {
        /// <param name="site">The site's name, for error messages ("Rhythmverse answered HTTP 404").</param>
        /// <returns>False if the answer was a web page rather than a file (nothing is written then).</returns>
        public static async Task<bool> TryFetchAsync(HttpClient http, string url, string referer, string destination,
            IProgress<(long Bytes, long? Total)> progress, string site, CancellationToken cancel)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, url))
            {
                if (!string.IsNullOrEmpty(referer)) request.Headers.Referrer = new Uri(referer);
                using (var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                        throw new IOException($"{site} answered HTTP {(int) response.StatusCode} {response.ReasonPhrase}.");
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
    }
}
