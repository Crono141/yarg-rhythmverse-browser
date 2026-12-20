using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Sources.Rhythmverse
{
    /// <summary>
    /// Talks to Rhythmverse's website API. It's undocumented and can change without notice, so everything about it is
    /// kept in this class, the parser and the models, and the official token-based API can replace it once it exists.
    ///
    /// Etiquette (the handoff's rules): only requests a player triggered; one list or search request at a time; a
    /// normal browser User-Agent; pages and the filter dictionary are cached on disk. Nothing here crawls or
    /// prefetches. Every call is async and safe to run off Unity's main thread.
    /// </summary>
    public sealed class RhythmverseClient : IDisposable
    {
        public const string Game = "yarg";

        /// <summary>The handoff asks for a normal browser User-Agent.</summary>
        public const string DefaultUserAgent =
            "Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

        /// <summary>The search endpoint needs at least this many characters; shorter text browses the list instead.</summary>
        public const int MinSearchLength = 3;

        private readonly HttpClient _http;
        private readonly ResponseCache _cache;
        private readonly SemaphoreSlim _oneAtATime = new SemaphoreSlim(1, 1);
        /// <summary>Album art has its own one-at-a-time queue, so a slow image never holds up a page of results.</summary>
        private readonly SemaphoreSlim _oneArtAtATime = new SemaphoreSlim(1, 1);

        /// <summary>The last response body received from Rhythmverse (not from the cache), for saving test fixtures.</summary>
        public string LastResponse { get; private set; }

        /// <param name="handler">For tests; null uses the normal network stack.</param>
        /// <param name="cache">Null caches nothing.</param>
        public RhythmverseClient(HttpMessageHandler handler = null, ResponseCache cache = null, string userAgent = DefaultUserAgent)
        {
            _http = handler != null ? new HttpClient(handler) : new HttpClient();
            _http.Timeout = TimeSpan.FromSeconds(30);
            _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", userAgent);
            _http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/javascript, */*; q=0.01");
            // The site's own pages send this with their API calls.
            _http.DefaultRequestHeaders.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");
            _cache = cache;
        }

        /// <summary>A page of YARG-compatible files: searched when the text has 3+ characters, else browsed.</summary>
        public async Task<SongPage> SearchAsync(SearchQuery query, CancellationToken cancel = default)
        {
            string url = UrlFor(query);
            var form = BuildForm(query);
            string json = await PostCachedAsync(url, form, ResponseCache.PageMaxAge, cancel).ConfigureAwait(false);
            return RhythmverseParser.ParseSongPage(json, ClampPage(query.Page), ClampRecords(query.Records));
        }

        /// <summary>Labels for filter codes, difficulties and YARG's instruments.</summary>
        public async Task<RhythmverseDictionary> GetDictionaryAsync(CancellationToken cancel = default)
        {
            const string cacheKey = "GET /api/yarg/dictionary/list";
            string json = _cache?.GetText(cacheKey, ResponseCache.DictionaryMaxAge);
            if (json == null)
            {
                // Without a cache-buster this endpoint sometimes answers with HTML.
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                string url = $"{RhythmverseParser.BaseUrl}/api/{Game}/dictionary/list?_={now}";
                json = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, url), cancel).ConfigureAwait(false);
                var dictionary = RhythmverseParser.ParseDictionary(json); // throws before a bad answer gets cached
                _cache?.PutText(cacheKey, json);
                return dictionary;
            }
            return RhythmverseParser.ParseDictionary(json);
        }

        /// <summary>Which filters exist and their control type: <c>data.types.&lt;key&gt;</c> is select2, checkbox, input, radio or null.</summary>
        public async Task<JObject> GetFiltersAsync(CancellationToken cancel = default)
        {
            string url = $"{RhythmverseParser.BaseUrl}/api/{Game}/filters/list/for_form";
            string json = await PostCachedAsync(url, new List<KeyValuePair<string, string>>(), ResponseCache.DictionaryMaxAge, cancel)
                .ConfigureAwait(false);
            return RhythmverseParser.ParseData(json);
        }

        // ------------------------------------------------------------ requests

        /// <summary>
        /// The album art for a song, cached for <see cref="ResponseCache.ArtMaxAge"/>. Only images on rhythmverse.co are
        /// fetched; anything else, or no art, gives null.
        /// </summary>
        public async Task<byte[]> GetAlbumArtAsync(SongFile song, CancellationToken cancel = default)
        {
            string url = song?.AlbumArtUrl ?? "";
            if (!IsOwnImage(url)) return null;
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
                    if (bytes.Length == 0 || bytes.Length > MaxArtBytes) return null;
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
                return null; // timed out
            }
            finally
            {
                _oneArtAtATime.Release();
            }
        }

        private const int MaxArtBytes = 8 * 1024 * 1024;

        public static bool IsOwnImage(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
            (uri.Host == "rhythmverse.co" || uri.Host.EndsWith(".rhythmverse.co", StringComparison.Ordinal));

        public static bool IsSearch(SearchQuery query) => (query.Text ?? "").Trim().Length >= MinSearchLength;

        public static string UrlFor(SearchQuery query) =>
            $"{RhythmverseParser.BaseUrl}/api/{Game}/songfiles/{(IsSearch(query) ? "search/live" : "list")}";

        /// <summary>The form fields for a list or search request, in a stable order (they're also the cache key).</summary>
        public static List<KeyValuePair<string, string>> BuildForm(SearchQuery query)
        {
            var form = new List<KeyValuePair<string, string>>
            {
                Pair("sort[0][sort_by]", SortField(query.Sort)),
                Pair("sort[0][sort_order]", query.IsDescending ? "DESC" : "ASC"),
                Pair("data_type", "full"),
                Pair("page", ClampPage(query.Page).ToString()),
                Pair("records", ClampRecords(query.Records).ToString()),
            };
            if (IsSearch(query)) form.Add(Pair("text", query.Text.Trim()));

            // Filters go in as plain top-level fields; several values for one key as key[]=... (genre[] is known to work).
            foreach (var filter in query.Filters.OrderBy(f => f.Key, StringComparer.Ordinal))
            {
                var values = filter.Value.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).ToList();
                if (values.Count == 1) form.Add(Pair(filter.Key, values[0]));
                else foreach (var value in values) form.Add(Pair(filter.Key + "[]", value));
            }
            return form;
        }

        /// <summary>
        /// The site's sort fields, as its own browse page sends them (checked live on 2026-12-19). See docs/RHYTHMVERSE.md.
        /// </summary>
        public static string SortField(SongSort sort) => sort switch
        {
            SongSort.MostDownloaded => "downloads",
            SongSort.MostThanked => "downloads", // thanks can't be sorted by; the browser sorts the loaded result itself
            SongSort.Title => "title",
            SongSort.Artist => "artist",
            SongSort.Charter => "author",
            SongSort.Length => "length",
            SongSort.ReleaseDate => "release_date",
            _ => "update_date",
        };

        private static int ClampPage(int page) => Math.Max(1, page);
        private static int ClampRecords(int records) => Math.Min(100, Math.Max(1, records));

        private static KeyValuePair<string, string> Pair(string key, string value) => new KeyValuePair<string, string>(key, value);

        private async Task<string> PostCachedAsync(string url, List<KeyValuePair<string, string>> form, TimeSpan maxAge, CancellationToken cancel)
        {
            string cacheKey = "POST " + url + "?" + string.Join("&", form.Select(p => p.Key + "=" + p.Value));
            string cached = _cache?.GetText(cacheKey, maxAge);
            if (cached != null) return cached;

            string json = await SendAsync(() => new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new FormUrlEncodedContent(form),
            }, cancel).ConfigureAwait(false);

            // Only cache answers that parse as a successful envelope; errors and HTML pages get retried next time.
            try { RhythmverseParser.ParseData(json); }
            catch (SourceException) { return json; }
            _cache?.PutText(cacheKey, json);
            return json;
        }

        /// <summary>One request at a time, whoever asks.</summary>
        private async Task<string> SendAsync(Func<HttpRequestMessage> makeRequest, CancellationToken cancel)
        {
            await _oneAtATime.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                using (var request = makeRequest())
                using (var response = await _http.SendAsync(request, cancel).ConfigureAwait(false))
                {
                    string body = response.Content != null ? await response.Content.ReadAsStringAsync().ConfigureAwait(false) : "";
                    if (!response.IsSuccessStatusCode)
                        throw new SourceException($"Rhythmverse answered HTTP {(int) response.StatusCode} {response.ReasonPhrase}.");
                    LastResponse = body;
                    return body;
                }
            }
            catch (HttpRequestException e)
            {
                throw new SourceException("Couldn't reach Rhythmverse: " + e.Message, e);
            }
            catch (TaskCanceledException e) when (!cancel.IsCancellationRequested)
            {
                throw new SourceException("Rhythmverse took too long to answer.", e);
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
