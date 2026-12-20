using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Xunit;
using YargSongBrowser.Browse;
using YargSongBrowser.Sources;
using YargSongBrowser.Sources.Encore;

namespace YargSongBrowser.Tests
{
    /// <summary>Chorus Encore, against answers saved from api.enchor.us on 2026-12-20.</summary>
    public class EncoreTests
    {
        private static SongPage IronMaiden() => EncoreParser.ParseSongPage(ParserTests.Fixture("encore-search-iron-maiden.real.json"), 1);
        private static SongPage Newest() => EncoreParser.ParseSongPage(ParserTests.Fixture("encore-browse.real.json"), 1);

        [Fact]
        public void A_real_search_parses_every_chart_and_pages_by_ten()
        {
            var page = IronMaiden();
            Assert.Equal(151, page.TotalFiltered);
            Assert.Equal(10, page.Songs.Count);
            Assert.Equal(10, page.Returned);
            Assert.True(page.HasMore);
            Assert.All(page.Songs, s =>
            {
                Assert.Equal("encore", s.Source);
                Assert.Matches("^[0-9a-f]{32}$", s.FileId);
                Assert.NotEqual("", s.Title);
                Assert.False(s.IsCon);
                Assert.False(s.IsExternal);
                Assert.EndsWith(".sng", s.DownloadUrl);
            });
        }

        [Fact]
        public void A_real_chart_maps_its_fields_file_and_art()
        {
            var song = IronMaiden().Songs[0];
            Assert.Equal("Iron Maiden", song.Title);
            Assert.Equal("Iron Maiden", song.Artist);
            Assert.Equal("Sygenysis + Nunchuck", song.Charter);
            Assert.Equal(1980, song.Year);
            Assert.Equal(220, song.SongLengthSeconds);
            Assert.Equal("https://files.enchor.us/b7840b869e3c5312148fc10c669b2ac3.sng", song.DownloadUrl);
            Assert.Equal("", song.NoVideoUrl);
            Assert.Equal("https://files.enchor.us/5d2693084a09308b59ed9d99d86e30ff.jpg", song.AlbumArtUrl);
            Assert.Equal("2021-10-21 02:43:53", song.FileUpdated);
            Assert.Equal(4, song.Difficulty("drums"));
            Assert.Equal(4, song.Difficulty("vocals"));
            Assert.Equal(-1, song.Difficulty("keys"));
            Assert.Equal("Iron Maiden - Iron Maiden (Sygenysis + Nunchuck).sng", song.FileName);
            Assert.Equal("Rock Band 2 DLC", IronMaiden().Songs[1].GameSource);
            Assert.Equal("rb2dlc", IronMaiden().Songs[1].Origin);
        }

        [Fact]
        public void Newer_charts_live_under_their_encoder_version_and_videos_have_a_smaller_copy()
        {
            var song = Newest().Songs.Single(s => s.FileId == "35dd7e1ec2ddf118df542dc88e0a3dd5");
            Assert.True(song.HasVideo);
            Assert.Equal("https://files.enchor.us/charts/v2/35dd7e1ec2ddf118df542dc88e0a3dd5.sng", song.DownloadUrl);
            Assert.Equal("https://files.enchor.us/charts/v2/35dd7e1ec2ddf118df542dc88e0a3dd5_novideo.sng", song.NoVideoUrl);
            Assert.Equal(song.DownloadUrl, EncoreSource.UrlFor(song, wantVideo: true));
            Assert.Equal(song.NoVideoUrl, EncoreSource.UrlFor(song, wantVideo: false));
            var plain = IronMaiden().Songs[0];
            Assert.Equal(plain.DownloadUrl, EncoreSource.UrlFor(plain, wantVideo: false));
        }

        [Fact]
        public void Browsing_lists_the_newest_charts_first()
        {
            var dates = Newest().Songs.Select(s => s.FileUpdated).ToList();
            Assert.Equal(dates.OrderByDescending(d => d, StringComparer.Ordinal), dates);
        }

        [Fact]
        public void The_request_matches_the_site_and_names_one_instrument_encore_can_filter()
        {
            var empty = JObject.Parse(EncoreClient.RequestBody("", 3, new List<string>()));
            Assert.Equal("*", (string) empty["search"]);
            Assert.Equal(3, (int) empty["page"]);
            Assert.Equal(JTokenType.Null, empty["instrument"].Type);
            Assert.Equal("website", (string) empty["source"]);

            var band = JObject.Parse(EncoreClient.RequestBody(" Iron Maiden ", 1, BrowseOptions.ParseParts(BrowseOptions.FullBand)));
            Assert.Equal("Iron Maiden", (string) band["search"]);
            Assert.Equal("drums", (string) band["instrument"]); // the rarest of the four Encore knows; vocals it can't filter
            Assert.Equal("keys", (string) JObject.Parse(EncoreClient.RequestBody("x", 1, new[] { "guitar", "keys" }))["instrument"]);
            Assert.Equal(JTokenType.Null, JObject.Parse(EncoreClient.RequestBody("x", 1, new[] { "vocals" }))["instrument"].Type);
        }

        [Fact]
        public void Charts_missing_a_chosen_part_are_left_out_but_still_count_for_paging()
        {
            var page = EncoreClient.KeepCharted(IronMaiden(), BrowseOptions.ParseParts(BrowseOptions.FullBand));
            Assert.Equal(new[] { "Iron Maiden", "Iron Maiden (Live)", "Phantom of the Opera" }, page.Songs.Select(s => s.Title));
            Assert.Equal(10, page.Returned);
            Assert.True(page.HasMore);
        }

        private sealed class FakeHandler : HttpMessageHandler
        {
            public readonly List<(string Url, string Body, string Origin)> Requests = new();
            public string Response = ParserTests.Fixture("encore-search-iron-maiden.real.json");
            public HttpStatusCode Status = HttpStatusCode.Created; // Encore answers 201

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
            {
                string body = request.Content != null ? await request.Content.ReadAsStringAsync(cancel) : "";
                lock (Requests) Requests.Add((request.RequestUri.ToString(), body, string.Join(",", request.Headers.GetValues("Origin"))));
                return new HttpResponseMessage(Status) { Content = new StringContent(Response) };
            }
        }

        [Fact]
        public async Task The_client_posts_json_to_the_search_api_and_caches_the_page()
        {
            var handler = new FakeHandler();
            var cache = new ResponseCache(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "encore-cache-test-" + Guid.NewGuid().ToString("N")));
            using var source = new EncoreSource(cache, handler);
            var query = new SearchQuery { Text = "Iron Maiden" };
            var first = await source.SearchAsync(query);
            var again = await source.SearchAsync(query);
            Assert.Single(handler.Requests);
            Assert.Equal("https://api.enchor.us/v1/search", handler.Requests[0].Url);
            Assert.Equal("https://www.enchor.us", handler.Requests[0].Origin);
            Assert.Equal(10, first.Songs.Count);
            Assert.Equal(10, again.Songs.Count);
        }

        [Fact]
        public async Task A_busy_answer_is_said_plainly()
        {
            var handler = new FakeHandler { Status = (HttpStatusCode) 429, Response = "{}" };
            using var source = new EncoreSource(null, handler);
            var e = await Assert.ThrowsAsync<SourceException>(() => source.SearchAsync(new SearchQuery { Text = "abc" }));
            Assert.Contains("busy", e.Message);
        }

        [Fact]
        public void Only_newest_can_be_browsed_on_encore()
        {
            using var source = new EncoreSource();
            Assert.True(source.CanBrowseBy(SongSort.Newest, descending: true));
            Assert.False(source.CanBrowseBy(SongSort.Newest, descending: false));
            Assert.False(source.CanBrowseBy(SongSort.Artist, descending: false));
        }
    }
}
