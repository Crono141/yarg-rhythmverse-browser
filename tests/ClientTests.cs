using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using YargSongBrowser.Sources;
using YargSongBrowser.Sources.Rhythmverse;

namespace YargSongBrowser.Tests
{
    public class ClientTests
    {
        /// <summary>Answers every request with a fixed body and records what was asked.</summary>
        private sealed class FakeHandler : HttpMessageHandler
        {
            public readonly List<(HttpMethod Method, string Url, string Body, string UserAgent, string RequestedWith)> Requests = new();
            public string Response = ParserTests.Fixture("search-iron-maiden-drums.synthetic.json");
            public HttpStatusCode Status = HttpStatusCode.OK;
            public TimeSpan Delay = TimeSpan.Zero;
            private int _inFlight;
            public int MaxInFlight;

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
            {
                int now = Interlocked.Increment(ref _inFlight);
                lock (Requests) MaxInFlight = Math.Max(MaxInFlight, now);
                try
                {
                    string body = request.Content != null ? await request.Content.ReadAsStringAsync(cancel) : "";
                    lock (Requests)
                        Requests.Add((request.Method, request.RequestUri.ToString(), body,
                            request.Headers.UserAgent.ToString(), string.Join(",", request.Headers.GetValues("X-Requested-With"))));
                    if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancel);
                    return new HttpResponseMessage(Status) { Content = new StringContent(Response) };
                }
                finally { Interlocked.Decrement(ref _inFlight); }
            }
        }

        private static string NewCacheFolder() => Path.Combine(Path.GetTempPath(), "rv-cache-test-" + Guid.NewGuid().ToString("N"));

        [Fact]
        public void Short_text_browses_the_list_and_longer_text_searches()
        {
            Assert.EndsWith("/api/yarg/songfiles/list", RhythmverseClient.UrlFor(new SearchQuery { Text = "ab" }));
            Assert.EndsWith("/api/yarg/songfiles/search/live", RhythmverseClient.UrlFor(new SearchQuery { Text = " abc " }));
            Assert.DoesNotContain(RhythmverseClient.BuildForm(new SearchQuery { Text = "ab" }), p => p.Key == "text");
        }

        [Fact]
        public void The_form_has_sort_paging_text_and_filters()
        {
            var query = new SearchQuery { Text = "Iron Maiden", Page = 0, Records = 500, Sort = SongSort.MostDownloaded }
                .Filter("instrument", "drums")
                .Filter("genre", "metal", "rock");
            var form = RhythmverseClient.BuildForm(query).Select(p => p.Key + "=" + p.Value).ToList();
            Assert.Equal(new[]
            {
                "sort[0][sort_by]=downloads", "sort[0][sort_order]=DESC", "data_type=full", "page=1", "records=100",
                "text=Iron Maiden", "genre[]=metal", "genre[]=rock", "instrument=drums",
            }, form);
        }

        [Theory]
        [InlineData(SongSort.Newest, null, "update_date", "DESC")]
        [InlineData(SongSort.MostDownloaded, null, "downloads", "DESC")]
        [InlineData(SongSort.Title, null, "title", "ASC")]
        [InlineData(SongSort.Title, true, "title", "DESC")]
        [InlineData(SongSort.Artist, null, "artist", "ASC")]
        [InlineData(SongSort.Charter, null, "author", "ASC")]
        [InlineData(SongSort.Length, null, "length", "ASC")]
        [InlineData(SongSort.ReleaseDate, null, "release_date", "DESC")]
        [InlineData(SongSort.ReleaseDate, false, "release_date", "ASC")]
        public void Each_sort_maps_to_the_sites_field_and_direction(SongSort sort, bool? descending, string field, string order)
        {
            var form = RhythmverseClient.BuildForm(new SearchQuery { Sort = sort, Descending = descending });
            Assert.Contains(form, p => p.Key == "sort[0][sort_by]" && p.Value == field);
            Assert.Contains(form, p => p.Key == "sort[0][sort_order]" && p.Value == order);
        }

        [Fact]
        public void Rows_without_song_data_are_left_out()
        {
            const string json = "{\"status\":\"success\",\"data\":{\"records\":{\"total_available\":3,\"total_filtered\":3,\"returned\":3}," +
                "\"pagination\":{\"start\":0,\"records\":3,\"page\":1},\"songs\":[" +
                "{\"data\":null,\"file\":{\"file_id\":\"a\"}}," +
                "{\"data\":{},\"file\":{\"file_id\":\"b\"}}," +
                "{\"data\":{\"title\":\"Song\",\"artist\":\"Band\"},\"file\":{\"file_id\":\"c\"}}]}}";
            var page = RhythmverseParser.ParseSongPage(json, 1, 3);
            Assert.Equal(new[] { "c" }, page.Songs.Select(s => s.FileId));
        }

        [Fact]
        public async Task Sends_a_form_post_with_browser_headers_and_parses_the_answer()
        {
            var handler = new FakeHandler();
            using var client = new RhythmverseClient(handler);
            var page = await client.SearchAsync(new SearchQuery { Text = "Iron Maiden" }.Filter("instrument", "drums"));

            Assert.Equal(3, page.Songs.Count);
            var request = Assert.Single(handler.Requests);
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://rhythmverse.co/api/yarg/songfiles/search/live", request.Url);
            Assert.Contains("text=Iron+Maiden", request.Body);
            Assert.Contains("instrument=drums", request.Body);
            Assert.Contains("sort%5B0%5D%5Bsort_by%5D=update_date", request.Body);
            Assert.StartsWith("Mozilla/5.0", request.UserAgent);
            Assert.Equal("XMLHttpRequest", request.RequestedWith);
            Assert.Equal(handler.Response, client.LastResponse);
        }

        [Fact]
        public async Task A_cached_page_costs_no_second_request_but_a_different_page_does()
        {
            var handler = new FakeHandler();
            using var client = new RhythmverseClient(handler, new ResponseCache(NewCacheFolder()));
            await client.SearchAsync(new SearchQuery { Text = "Iron Maiden" });
            await client.SearchAsync(new SearchQuery { Text = "Iron Maiden" });
            Assert.Single(handler.Requests);
            await client.SearchAsync(new SearchQuery { Text = "Iron Maiden", Page = 2 });
            Assert.Equal(2, handler.Requests.Count);
        }

        [Fact]
        public async Task Errors_are_not_cached()
        {
            var handler = new FakeHandler { Response = ParserTests.Fixture("error.synthetic.json") };
            using var client = new RhythmverseClient(handler, new ResponseCache(NewCacheFolder()));
            await Assert.ThrowsAsync<SourceException>(() => client.SearchAsync(new SearchQuery()));
            await Assert.ThrowsAsync<SourceException>(() => client.SearchAsync(new SearchQuery()));
            Assert.Equal(2, handler.Requests.Count);
        }

        [Fact]
        public async Task Http_errors_become_rhythmverse_exceptions()
        {
            var handler = new FakeHandler { Status = HttpStatusCode.ServiceUnavailable };
            using var client = new RhythmverseClient(handler);
            var e = await Assert.ThrowsAsync<SourceException>(() => client.SearchAsync(new SearchQuery()));
            Assert.Contains("503", e.Message);
        }

        [Fact]
        public async Task Only_one_request_at_a_time()
        {
            var handler = new FakeHandler { Delay = TimeSpan.FromMilliseconds(50) };
            using var client = new RhythmverseClient(handler);
            await Task.WhenAll(Enumerable.Range(1, 5).Select(p => client.SearchAsync(new SearchQuery { Page = p })));
            Assert.Equal(5, handler.Requests.Count);
            Assert.Equal(1, handler.MaxInFlight);
        }

        [Fact]
        public async Task The_dictionary_uses_a_cache_buster_and_is_cached()
        {
            var handler = new FakeHandler { Response = ParserTests.Fixture("dictionary.synthetic.json") };
            using var client = new RhythmverseClient(handler, new ResponseCache(NewCacheFolder()));
            var data = await client.GetDictionaryAsync();
            await client.GetDictionaryAsync();
            Assert.Equal("Drums", (string) data.Raw["instrument"]["drums"]);
            var request = Assert.Single(handler.Requests);
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Matches(@"/api/yarg/dictionary/list\?_=\d+$", request.Url);
        }

        [Fact]
        public void The_cache_honors_its_maximum_age()
        {
            var cache = new ResponseCache(NewCacheFolder());
            cache.PutText("k", "v");
            Assert.Equal("v", cache.GetText("k", TimeSpan.FromMinutes(1)));
            Assert.Null(cache.GetText("k", TimeSpan.Zero - TimeSpan.FromSeconds(1)));
            Assert.Null(cache.GetText("missing", TimeSpan.FromDays(1)));
        }
    }
}
