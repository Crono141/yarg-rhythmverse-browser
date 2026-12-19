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
