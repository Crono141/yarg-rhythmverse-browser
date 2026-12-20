using System.Linq;
using Xunit;
using YargSongBrowser.Browse;
using YargSongBrowser.Sources;
using YargSongBrowser.Sources.Rhythmverse;

namespace YargSongBrowser.Tests
{
    public class SectionTests
    {
        [Theory]
        [InlineData("Aces High", "A")]
        [InlineData("  zero", "Z")]
        [InlineData("Ägypten", "A")]
        [InlineData("(Believed You Were) Lucky", "#")]
        [InlineData("3 Libras", "#")]
        [InlineData("어쩌다 보니", "#")]
        [InlineData("", "#")]
        public void LettersLikeTheLibrary(string text, string expected) => Assert.Equal(expected, Sections.Letter(text));

        [Theory]
        [InlineData(null, "Unknown Length")]
        [InlineData(179L, "Short (Under 3 Min)")]
        [InlineData(180L, "Medium (3-5 Min)")]
        [InlineData(419L, "Long (5-7 Min)")]
        [InlineData(32767L, "Epic (Over 7 Min)")]
        public void LengthBandsAreYargs(long? seconds, string expected) => Assert.Equal(expected, Sections.LengthBand(seconds));

        [Fact]
        public void EachSortHasItsSection()
        {
            var song = new SongFile { Title = "Beat It", Artist = "Michael Jackson", Charter = "Harmonix", Year = 1982,
                                      SongLengthSeconds = 258, FileUpdated = "2026-12-01 18:22:05", Downloads = 23373 };
            Assert.Equal("B", Sections.For(song, SongSort.Title));
            Assert.Equal("Michael Jackson", Sections.For(song, SongSort.Artist));
            Assert.Equal("Harmonix", Sections.For(song, SongSort.Charter));
            Assert.Equal("1982", Sections.For(song, SongSort.ReleaseDate));
            Assert.Equal("Medium (3-5 Min)", Sections.For(song, SongSort.Length));
            Assert.Equal("December 2026", Sections.For(song, SongSort.Newest));
            Assert.Equal("10,000+ Downloads", Sections.For(song, SongSort.MostDownloaded));
            song.Year = 0;
            Assert.Equal("Unknown Year", Sections.For(song, SongSort.ReleaseDate));
        }

        [Fact]
        public void SongSortsPutSymbolsFirstAsOneSectionAndUnknownsLast()
        {
            SongFile S(string title, long? year = null) => new SongFile { Source = "t", FileId = title, Title = title, Artist = "A", Year = year };
            var songs = new[] { S("Zebra"), S("(Blood Rivers)"), S("3 Libras"), S("어쩌다"), S("apple"), S("Être") };
            var ordered = songs.OrderBy(s => s, SongOrder.For(SongSort.Title, false)).Select(s => Sections.For(s, SongSort.Title)).ToList();
            Assert.Equal(new[] { "#", "#", "#", "A", "E", "Z" }, ordered);

            var years = new[] { S("a", 1999), S("b", null), S("c", 2024), S("d", 0) };
            Assert.Equal(new[] { "c", "a", "b", "d" }, years.OrderBy(s => s, SongOrder.For(SongSort.ReleaseDate, true)).Select(s => s.Title));
            Assert.Equal(new[] { "a", "c", "b", "d" }, years.OrderBy(s => s, SongOrder.For(SongSort.ReleaseDate, false)).Select(s => s.Title));
        }

        [Fact]
        public void TheBetterChartOfASongComesFirst()
        {
            SongFile C(string id, long? thanks, long? downloads, bool con = false) =>
                new SongFile { Source = "t", FileId = id, Title = "Money", Artist = "Pink Floyd", Thanks = thanks, Downloads = downloads, IsCon = con };
            var charts = new[] { C("few", 2, 900), C("con", 99, 9999, con: true), C("liked", 15, 345), C("tie", 15, 500), C("none", null, null) };
            Assert.Equal(new[] { "tie", "liked", "few", "none", "con" },
                charts.OrderBy(s => s, SongOrder.For(SongSort.Title, false)).Select(s => s.FileId));
        }

        [Fact]
        public void MostThankedSortsAndBandsByThanks()
        {
            SongFile C(string id, long? thanks) => new SongFile { Source = "t", FileId = id, Title = id, Artist = "A", Thanks = thanks };
            var songs = new[] { C("a", 3), C("b", null), C("c", 120), C("d", 15) };
            var ordered = songs.OrderBy(s => s, SongOrder.For(SongSort.MostThanked, true)).ToList();
            Assert.Equal(new[] { "c", "d", "a", "b" }, ordered.Select(s => s.FileId));
            Assert.Equal(new[] { "100+ Thanks", "10+ Thanks", "1-9 Thanks", null },
                ordered.Select(s => Sections.For(s, SongSort.MostThanked)));
            Assert.Equal("No Thanks Yet", Sections.ThanksBand(0)); // counted, none yet
            Assert.Null(Sections.DownloadBand(null)); // a store that doesn't count downloads (Chorus Encore): no header
        }

        [Fact]
        public void QualityLineSaysWhatTheSourceGave()
        {
            var song = new SongFile { Thanks = 15, Downloads = 345, AllDifficulties = true, AudioType = "full", OtherCharts = 3 };
            Assert.Equal("15 Thanks · 345 Downloads · All Difficulties · Multitrack", SongRow.Quality(song));
            Assert.Equal("15 Thanks", SongRow.ThanksShort(song));
            Assert.Equal("3 Other Charts of This Song", SongRow.OtherCharts(song));
            Assert.Equal("1 Thank · Expert Only", SongRow.Quality(new SongFile { Thanks = 1, AllDifficulties = false, AudioType = "single" }));
            Assert.Equal("", SongRow.Quality(new SongFile()));
        }

        [Fact]
        public void RealResponsesCarryChartQuality()
        {
            var page = RhythmverseParser.ParseSongPage(System.IO.File.ReadAllText(System.IO.Path.Combine("fixtures", "search-iron-maiden-drums.real.json")), 1, 25);
            var bloodBrothers = page.Songs.First(s => s.Title == "Blood Brothers");
            Assert.Equal(15, bloodBrothers.Thanks);
            Assert.True(bloodBrothers.AllDifficulties);
            Assert.Equal("full", bloodBrothers.AudioType);
            Assert.Equal(3, bloodBrothers.OtherCharts);
            var genghis = page.Songs.First(s => s.Title == "Genghis Khan");
            Assert.False(genghis.AllDifficulties); // drums, guitar and bass: Expert only
        }

        [Fact]
        public void OfficialStoreDlcIsMarkedAndCommunityHostsAreNot()
        {
            // Real page (title order, page 3): official Harmonix DLC links to the Xbox Marketplace or says "none";
            // Guitar Hero conversions (source_activision) download from Rhythmverse; customs use Drive, MediaFire...
            var page = RhythmverseParser.ParseSongPage(System.IO.File.ReadAllText(System.IO.Path.Combine("fixtures", "browse-title-page3.real.json")), 3, 100);
            var storeOnly = page.Songs.Where(s => s.StoreOnly).ToList();
            Assert.Equal(6, storeOnly.Count);
            Assert.All(storeOnly, s => Assert.Equal("source_harmonix", s.Uploader));
            Assert.Contains(page.Songs, s => s.Uploader == "source_activision" && !s.StoreOnly);
            Assert.Contains(page.Songs, s => s.ExternalUrl.Contains("drive.google.com") && !s.StoreOnly);
            Assert.Contains(page.Songs, s => s.ExternalUrl.Contains("mediafire.com") && !s.StoreOnly);
            Assert.DoesNotContain(page.Songs, s => s.ExternalUrl == "none");
        }

        [Fact]
        public void TitlesSortTheWayRhythmverseSendsThem()
        {
            // Crono141's video, the start of Song order: punctuation, then digits, then letters, as the server sends them.
            var titles = new[] { "\"Incredible Crisis!\" Theme #1", "\"Libera Me\" From Hell", "#1 Crush", "#1 Zero", "#41", "#9 Dream", "#Addicted", "$1000 Wedding" };
            var shuffled = titles.Reverse().Select(t => new SongFile { Source = "t", FileId = t, Title = t, Artist = "A" }).ToList();
            var sorted = shuffled.OrderBy(x => x, SongOrder.For(SongSort.Title, false)).Select(x => x.Title);
            Assert.Equal(titles, sorted);
        }

        [Fact]
        public void ARealTitlePageIsAlreadyInOurOrder()
        {
            // Page 3 of the title sort, as Rhythmverse sent it: consecutive songs should almost never be out of our order,
            // or the browser would hold songs back or slot them in above the player.
            var page = RhythmverseParser.ParseSongPage(System.IO.File.ReadAllText(System.IO.Path.Combine("fixtures", "browse-title-page3.real.json")), 3, 100);
            var order = SongOrder.For(SongSort.Title, false);
            int pairs = page.Songs.Count - 1;
            int backwards = Enumerable.Range(0, pairs).Count(i => SongOrder.ComparePrimary(page.Songs[i], page.Songs[i + 1], SongSort.Title, false) > 0);
            Assert.True(backwards <= pairs / 20, $"{backwards} of {pairs} neighbours are out of order");
        }

        [Fact]
        public void NamesAreHtmlDecoded()
        {
            const string json = "{\"status\":\"success\",\"data\":{\"records\":{\"total_available\":1,\"total_filtered\":1,\"returned\":1}," +
                "\"pagination\":{\"start\":0,\"records\":1,\"page\":1},\"songs\":[" +
                "{\"data\":{\"title\":\"&quot;40&quot;\",\"artist\":\"Simon &amp; Garfunkel\"},\"file\":{\"file_id\":\"a\",\"charter\":\"A &amp; B\"}}]}}";
            var song = RhythmverseParser.ParseSongPage(json, 1, 1).Songs.Single();
            Assert.Equal("\"40\"", song.Title);
            Assert.Equal("Simon & Garfunkel", song.Artist);
            Assert.Equal("A & B", song.Charter);
        }

        [Fact]
        public void HeadersMatchIgnoringCaseAndAccents()
        {
            Assert.True(Sections.Same("Blink-182", "blink-182"));
            Assert.True(Sections.Same("Beyoncé", "Beyonce"));
            Assert.False(Sections.Same("ZZ Top", "ZZ Top (WaveGroup)"));
        }

        [Fact]
        public void RealResponsesCarryRatingAndArt()
        {
            var page = RhythmverseParser.ParseSongPage(System.IO.File.ReadAllText(System.IO.Path.Combine("fixtures", "browse-top-downloads.real.json")), 1, 25);
            var sweetChild = page.Songs.First(s => s.Title == "Sweet Child o' Mine");
            Assert.Equal("ff", sweetChild.Rating);
            Assert.StartsWith("https://rhythmverse.co/assets/album_art/", sweetChild.AlbumArtUrl);
            Assert.Contains(page.Songs, s => s.Origin == "activision");
        }

        [Theory]
        [InlineData("https://rhythmverse.co/assets/album_art/s/x.png", true)]
        [InlineData("https://cdn.rhythmverse.co/x.png", true)]
        [InlineData("http://rhythmverse.co/x.png", false)]
        [InlineData("https://evil.example/rhythmverse.co.png", false)]
        [InlineData("https://notrhythmverse.co/x.png", false)]
        [InlineData("", false)]
        public void ArtIsOnlyFetchedFromTheSite(string url, bool allowed) => Assert.Equal(allowed, RhythmverseClient.IsOwnImage(url));
    }
}
