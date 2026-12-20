using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace YargSongBrowser.Sources.Encore
{
    /// <summary>
    /// Talks to Chorus Encore's search API (<c>api.enchor.us</c>), the one its own website uses. Same etiquette as the
    /// Rhythmverse client: only requests the player triggered, one at a time, a normal browser User-Agent, pages
    /// cached on disk for a few minutes. Notes on the API: docs/ENCORE.md.
    /// </summary>
    public sealed class EncoreClient : IDisposable
    {
        public const string ApiUrl = "https://api.enchor.us";

        /// <summary>
        /// The parts Encore can filter on itself, rarest first: the request names one (Encore takes a single
        /// instrument), and the browser's other parts are checked on each chart as the page arrives.
        /// </summary>
        private static readonly string[] ServerInstruments = { "keys", "drums", "bass", "guitar" };

        private readonly HttpClient _http;
        private readonly ResponseCache _cache;
        private readonly SemaphoreSlim _oneAtATime = new SemaphoreSlim(1, 1);
        private readonly SemaphoreSlim _oneArtAtATime = new SemaphoreSlim(1, 1);

        public string LastResponse { get; private set; }

        public EncoreClient(HttpMessageHandler handler = null, ResponseCache cache = null,
            string userAgent = Rhythmverse.RhythmverseClient.DefaultUserAgent)
        {
            _http = handler != null ? new HttpClient(handler) : new HttpClient();
            _http.Timeout = TimeSpan.FromSeconds(30);
            _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", userAgent);
            _http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
            _http.DefaultRequestHeaders.TryAddWithoutValidation("Origin", EncoreParser.SiteUrl);
            _http.DefaultRequestHeaders.TryAddWithoutValidation("Referer", EncoreParser.SiteUrl + "/");
            _cache = cache;
        }

        /// <summary>
        /// One page (10 charts) of a search, or of the newest charts when the text is empty. Charts missing one of the
        /// chosen parts are left out of the page; <see cref="SongPage.Returned"/> still counts them, so paging goes on.
        /// </summary>
        public async Task<SongPage> SearchAsync(SearchQuery query, CancellationToken cancel = default)
        {
            int page = Math.Max(1, query.Page);
            var parts = query.Filters.TryGetValue("instrument", out var chosen) ? chosen : new List<string>();
            string body = RequestBody(query.Text, page, parts);
            string cacheKey = "POST " + ApiUrl + "/v1/search " + body;
            string json = _cache?.GetText(cacheKey, ResponseCache.PageMaxAge);
            if (json == null)
            {
                json = await SendAsync(body, cancel).ConfigureAwait(false);
                var parsed = EncoreParser.ParseSongPage(json, page); // throws before a bad answer gets cached
                _cache?.PutText(cacheKey, json);
                return KeepCharted(parsed, parts);
            }
            return KeepCharted(EncoreParser.ParseSongPage(json, page), parts);
        }

        /// <summary>The JSON the site itself sends: <c>*</c> lists the newest charts.</summary>
        public static string RequestBody(string text, int page, IReadOnlyCollection<string> parts)
        {
            string instrument = ServerInstruments.FirstOrDefault(i => parts.Contains(i));
            var body = new JObject
            {
                ["search"] = string.IsNullOrWhiteSpace(text) ? "*" : text.Trim(),
                ["page"] = page,
                ["instrument"] = instrument,
                ["difficulty"] = null,
                ["drumType"] = null,
                ["drumsReviewed"] = false,
                ["source"] = "website",
            };
            return body.ToString(Newtonsoft.Json.Formatting.None);
        }

        public static SongPage KeepCharted(SongPage page, IReadOnlyCollection<string> parts)
        {
            if (parts.Count == 0) return page;
            page.Songs = page.Songs.Where(s => parts.All(p => s.Difficulty(p) is int tier && tier >= 0)).ToList();
            return page;
        }

        /// <summary>A chart's album art from Encore's file server, cached like Rhythmverse's; null if it has none.</summary>
        public async Task<byte[]> GetAlbumArtAsync(SongFile song, CancellationToken cancel = default)
        {
            string url = song?.AlbumArtUrl ?? "";
            if (!url.StartsWith(EncoreParser.FilesUrl + "/", StringComparison.Ordinal)) return null;
            string cacheKey = "ART " + url;
            var cached = _cache?.GetBytes(cacheKey, ResponseCache.ArtMaxAge);
            if (cached != null) return cached;

            await _oneArtAtATime.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                using (var response = await _http.GetAsync(url, cancel).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode) return null;
                    var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    if (bytes.Length == 0 || bytes.Length > 4 * 1024 * 1024) return null;
                    _cache?.PutBytes(cacheKey, bytes);
                    return bytes;
                }
            }
            catch (HttpRequestException)
            {
                return null;
            }
            catch (TaskCanceledException) when (!cancel.IsCancellationRequested)
            {
                return null;
            }
            finally
            {
                _oneArtAtATime.Release();
            }
        }

        private async Task<string> SendAsync(string body, CancellationToken cancel)
        {
            await _oneAtATime.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                using (var request = new HttpRequestMessage(HttpMethod.Post, ApiUrl + "/v1/search")
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json"),
                })
                using (var response = await _http.SendAsync(request, cancel).ConfigureAwait(false))
                {
                    string text = response.Content != null ? await response.Content.ReadAsStringAsync().ConfigureAwait(false) : "";
                    if ((int) response.StatusCode == 429)
                        throw new SourceException("Chorus Encore is busy. Try again in a moment.");
                    if (!response.IsSuccessStatusCode)
                        throw new SourceException($"Chorus Encore answered HTTP {(int) response.StatusCode} {response.ReasonPhrase}.");
                    LastResponse = text;
                    return text;
                }
            }
            catch (HttpRequestException e)
            {
                throw new SourceException("Couldn't reach Chorus Encore: " + e.Message, e);
            }
            catch (TaskCanceledException e) when (!cancel.IsCancellationRequested)
            {
                throw new SourceException("Chorus Encore took too long to answer.", e);
            }
            finally
            {
                _oneAtATime.Release();
            }
        }

        public void Dispose()
        {
            _http.Dispose();
            _oneAtATime.Dispose();
            _oneArtAtATime.Dispose();
        }
    }
}
