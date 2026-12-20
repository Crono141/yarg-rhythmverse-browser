using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Previews
{
    /// <summary>
    /// 30-second song previews from Deezer's public API (api.deezer.com, no account or key; Crono141, 2026-12-20). A
    /// preview is the original recording, found by the chart's artist and title: first an exact search
    /// (<c>artist:"..." track:"..."</c>), then a plain one, the best match picked by <see cref="PreviewMatch"/>.
    ///
    /// Only asked for the song the player has stopped on. The audio is cached (preview links carry an expiry token, so
    /// the link itself can't be), and so is "no preview", so a song is looked up once. One request at a time.
    /// </summary>
    public sealed class DeezerPreviews : IDisposable
    {
        public const string SearchUrl = "https://api.deezer.com/search";
        public static readonly TimeSpan AudioMaxAge = TimeSpan.FromDays(30);
        public static readonly TimeSpan NoPreviewMaxAge = TimeSpan.FromDays(7);
        private const int MaxAudioBytes = 4 * 1024 * 1024;

        private readonly HttpClient _http;
        private readonly ResponseCache _cache;
        private readonly SemaphoreSlim _oneAtATime = new SemaphoreSlim(1, 1);

        public DeezerPreviews(ResponseCache cache, HttpMessageHandler handler = null)
        {
            _cache = cache;
            _http = handler != null ? new HttpClient(handler, disposeHandler: false) : new HttpClient();
            _http.Timeout = TimeSpan.FromSeconds(15);
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(Sources.Rhythmverse.RhythmverseClient.DefaultUserAgent);
            _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }

        /// <summary>The preview's MP3 bytes for a chart's artist and title, or null when there's no preview.</summary>
        public async Task<byte[]> GetAudioAsync(string artist, string title, CancellationToken cancel)
        {
            string a = PreviewMatch.Plain(artist), t = PreviewMatch.Plain(title);
            if (a.Length == 0 || t.Length == 0) return null;
            string key = "DEEZER " + PreviewMatch.Key(a) + "|" + PreviewMatch.Key(t);

            var cached = _cache?.GetBytes(key, AudioMaxAge);
            if (cached != null) return cached.Length > 0 ? cached : null;
            if (_cache?.GetBytes(key + " NONE", NoPreviewMaxAge) != null) return null;

            await _oneAtATime.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                var (track, answered) = await FindAsync(a, t, cancel).ConfigureAwait(false);
                if (track == null)
                {
                    // Remember "no preview" only when Deezer answered; an unreachable Deezer is tried again next time.
                    if (answered) _cache?.PutBytes(key + " NONE", new byte[] { 0 });
                    return null;
                }
                byte[] audio = await DownloadAsync(track.PreviewUrl, cancel).ConfigureAwait(false);
                if (audio != null) _cache?.PutBytes(key, audio);
                return audio;
            }
            finally
            {
                _oneAtATime.Release();
            }
        }

        /// <summary>The matching track, and whether Deezer answered every search it was asked.</summary>
        private async Task<(PreviewTrack Track, bool Answered)> FindAsync(string artist, string title, CancellationToken cancel)
        {
            foreach (string query in Queries(artist, title))
            {
                string json = await GetStringAsync(SearchUrl + "?limit=10&q=" + Uri.EscapeDataString(query), cancel).ConfigureAwait(false);
                if (json == null || !JsonHasData(json)) return (null, false); // unreachable, refusing, or an error answer
                var track = PreviewMatch.Pick(ParseSearch(json), artist, title);
                if (track != null) return (track, true);
            }
            return (null, true);
        }

        /// <summary>A real search answer has a "data" list (an error answer, such as a quota message, has "error").</summary>
        private static bool JsonHasData(string json)
        {
            try { return JObject.Parse(json)["data"] is JArray; }
            catch (Exception) { return false; }
        }

        /// <summary>The searches tried in order: exact fields first, then plain words (finds "800 db cloud" for "800db cloud").</summary>
        public static IEnumerable<string> Queries(string artist, string title)
        {
            string a = artist.Replace("\"", ""), t = title.Replace("\"", "");
            yield return $"artist:\"{a}\" track:\"{t}\"";
            yield return $"{a} {t}";
        }

        /// <summary>Deezer's search answer as tracks; empty for an error answer.</summary>
        public static List<PreviewTrack> ParseSearch(string json)
        {
            var tracks = new List<PreviewTrack>();
            JObject root;
            try { root = JObject.Parse(json); }
            catch (Exception) { return tracks; }
            if (!(root["data"] is JArray data)) return tracks;
            foreach (var item in data.OfType<JObject>())
            {
                tracks.Add(new PreviewTrack
                {
                    Artist = (string) item["artist"]?["name"] ?? "",
                    Title = (string) item["title"] ?? "",
                    ShortTitle = (string) item["title_short"] ?? "",
                    Version = (string) item["title_version"] ?? "",
                    PreviewUrl = (string) item["preview"] ?? "",
                });
            }
            return tracks;
        }

        /// <summary>Preview audio comes from Deezer's own CDN only.</summary>
        public static bool IsPreviewHost(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
            (uri.Host == "dzcdn.net" || uri.Host.EndsWith(".dzcdn.net", StringComparison.Ordinal));

        private async Task<byte[]> DownloadAsync(string url, CancellationToken cancel)
        {
            if (!IsPreviewHost(url)) return null;
            try
            {
                using (var response = await _http.GetAsync(url, cancel).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode) return null;
                    var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    return bytes.Length > 0 && bytes.Length <= MaxAudioBytes ? bytes : null;
                }
            }
            catch (HttpRequestException) { return null; }
            catch (TaskCanceledException) when (!cancel.IsCancellationRequested) { return null; }
        }

        private async Task<string> GetStringAsync(string url, CancellationToken cancel)
        {
            try
            {
                using (var response = await _http.GetAsync(url, cancel).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode) return null;
                    var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    return Encoding.UTF8.GetString(bytes);
                }
            }
            catch (HttpRequestException) { return null; }
            catch (TaskCanceledException) when (!cancel.IsCancellationRequested) { return null; }
        }

        public void Dispose()
        {
            _http.Dispose();
            _oneAtATime.Dispose();
        }
    }
}
