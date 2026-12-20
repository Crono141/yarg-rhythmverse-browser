using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using YargSongBrowser.Previews;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Tests
{
    public class PreviewTests
    {
        private static List<PreviewTrack> Fixture(string name) =>
            DeezerPreviews.ParseSearch(File.ReadAllText(Path.Combine("fixtures", name)));

        [Fact]
        public void PicksTheStudioVersionOverLiveAndInstrumental()
        {
            // Real answer: the live version comes first; the plain studio track second.
            var pick = PreviewMatch.Pick(Fixture("deezer-loose-nightwish.real.json"), "Nightwish", "Dark Chest of Wonders");
            Assert.Equal("Dark Chest of Wonders", pick.Title);
            Assert.Equal("", pick.Version);
        }

        [Fact]
        public void MatchesTitlesThatDifferOnlyInSpacing()
        {
            // "800db cloud": the live and remix versions come first; "800 db cloud" is the studio track.
            var pick = PreviewMatch.Pick(Fixture("deezer-loose-100gecs.real.json"), "100 gecs", "800db cloud");
            Assert.Equal("800 db cloud", pick.Title);
        }

        [Fact]
        public void ChartTagsInBracketsDontStopAMatch()
        {
            var pick = PreviewMatch.Pick(Fixture("deezer-loose-zztop.real.json"), "ZZ Top (WaveGroup)", "La Grange");
            Assert.Equal("ZZ Top", pick.Artist);
            Assert.StartsWith("La Grange", pick.Title);
            Assert.Equal("La Grange", PreviewMatch.Plain("La Grange (2x Bass Pedal)"));
        }

        [Fact]
        public void AStrictAnswerWithARemasterStillMatches()
        {
            var pick = PreviewMatch.Pick(Fixture("deezer-strict-iron-maiden.real.json"), "Iron Maiden", "Hallowed Be Thy Name");
            Assert.NotNull(pick);
            Assert.True(DeezerPreviews.IsPreviewHost(pick.PreviewUrl));
        }

        [Fact]
        public void ALiveChartPrefersALiveRecording()
        {
            var tracks = new[]
            {
                new PreviewTrack { Artist = "Band", Title = "Song", ShortTitle = "Song", PreviewUrl = "https://x.dzcdn.net/a.mp3" },
                new PreviewTrack { Artist = "Band", Title = "Song (Live)", ShortTitle = "Song", Version = "(Live)", PreviewUrl = "https://x.dzcdn.net/b.mp3" },
            };
            Assert.Equal("Song", PreviewMatch.Pick(tracks, "Band", "Song").Title);
            Assert.Equal("Song (Live)", PreviewMatch.Pick(tracks, "Band", "Song (Live)").Title); // a live chart: the live recording
            Assert.Equal("Song (Live)", PreviewMatch.Pick(tracks, "Band", "Song Live").Title);
        }

        [Fact]
        public void OtherArtistsAndSongsAreRejected()
        {
            var tracks = new[]
            {
                new PreviewTrack { Artist = "Someone Else", Title = "Dark Chest of Wonders", PreviewUrl = "https://x.dzcdn.net/a.mp3" },
                new PreviewTrack { Artist = "Nightwish", Title = "Nemo", PreviewUrl = "https://x.dzcdn.net/b.mp3" },
                new PreviewTrack { Artist = "Nightwish", Title = "Dark Chest of Wonders", PreviewUrl = "" },
            };
            Assert.Null(PreviewMatch.Pick(tracks, "Nightwish", "Dark Chest of Wonders"));
            Assert.Empty(Fixture("deezer-strict-empty.real.json"));
        }

        [Theory]
        [InlineData("Guns N' Roses", "gunsnroses")]
        [InlineData("Simon & Garfunkel", "simonandgarfunkel")]
        [InlineData("Beyoncé (feat. Jay-Z)", "beyonce")]
        [InlineData("Song ft. Somebody", "song")]
        [InlineData("800 db cloud", "800dbcloud")]
        public void KeysIgnoreWhatDoesntIdentifyASong(string text, string key) => Assert.Equal(key, PreviewMatch.Key(text));

        [Theory]
        [InlineData("https://cdnt-preview.dzcdn.net/api/1/1/a.mp3?hdnea=x", true)]
        [InlineData("https://cdns-preview-d.dzcdn.net/stream/a.mp3", true)]
        [InlineData("http://cdnt-preview.dzcdn.net/a.mp3", false)]
        [InlineData("https://evil.example/dzcdn.net.mp3", false)]
        public void AudioOnlyFromDeezersCdn(string url, bool ok) => Assert.Equal(ok, DeezerPreviews.IsPreviewHost(url));

        // ------------------------------------------------------------ the client, with a fake network

        private sealed class FakeDeezer : HttpMessageHandler
        {
            public readonly List<string> Requests = new List<string>();
            public Func<string, HttpResponseMessage> Answer;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
            {
                string url = request.RequestUri.ToString();
                lock (Requests) Requests.Add(url);
                return Task.FromResult(Answer(url));
            }
        }

        private static HttpResponseMessage Json(string json) => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

        private static string Search(params (string Artist, string Title, string Preview)[] tracks) =>
            "{\"data\":[" + string.Join(",", tracks.Select(t =>
                $"{{\"title\":\"{t.Title}\",\"title_short\":\"{t.Title}\",\"title_version\":\"\",\"preview\":\"{t.Preview}\",\"artist\":{{\"name\":\"{t.Artist}\"}}}}")) + "],\"total\":" + tracks.Length + "}";

        [Fact]
        public async Task FindsDownloadsAndCachesTheAudio()
        {
            string folder = DownloadTests.NewFolder();
            var fake = new FakeDeezer
            {
                Answer = url => url.StartsWith(DeezerPreviews.SearchUrl)
                    ? Json(Search(("Iron Maiden", "Aces High", "https://cdnt-preview.dzcdn.net/aces.mp3")))
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 0xFF, 0xFB, 1, 2 }) },
            };
            using var previews = new DeezerPreviews(new ResponseCache(folder), fake);
            var audio = await previews.GetAudioAsync("Iron Maiden", "Aces High (2x Bass Pedal)", CancellationToken.None);
            Assert.Equal(new byte[] { 0xFF, 0xFB, 1, 2 }, audio);
            Assert.Equal(2, fake.Requests.Count);
            Assert.Contains("artist:\"Iron Maiden\" track:\"Aces High\"", Uri.UnescapeDataString(fake.Requests[0]));

            await previews.GetAudioAsync("Iron Maiden", "Aces High", CancellationToken.None);
            Assert.Equal(2, fake.Requests.Count); // from the cache
            Directory.Delete(folder, true);
        }

        [Fact]
        public async Task NoMatchIsRememberedButDeezerBeingDownIsNot()
        {
            string folder = DownloadTests.NewFolder();
            bool down = true;
            var fake = new FakeDeezer
            {
                Answer = url => down ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : Json(Search()),
            };
            using var previews = new DeezerPreviews(new ResponseCache(folder), fake);

            Assert.Null(await previews.GetAudioAsync("Obscure", "Custom Song", CancellationToken.None));
            int afterDown = fake.Requests.Count;
            down = false;
            Assert.Null(await previews.GetAudioAsync("Obscure", "Custom Song", CancellationToken.None));
            Assert.True(fake.Requests.Count > afterDown); // asked again once Deezer was back
            Assert.Equal(afterDown + 2, fake.Requests.Count); // exact search, then plain search

            int afterNone = fake.Requests.Count;
            Assert.Null(await previews.GetAudioAsync("Obscure", "Custom Song", CancellationToken.None));
            Assert.Equal(afterNone, fake.Requests.Count); // "no preview" remembered
            Directory.Delete(folder, true);
        }
    }
}
