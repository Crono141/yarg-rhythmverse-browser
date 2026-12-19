using System.Linq;
using System.Text.RegularExpressions;
using Xunit;
using YargSongBrowser.Sources;
using YargSongBrowser.Sources.Rhythmverse;

namespace YargSongBrowser.Tests
{
    /// <summary>
    /// Real responses from rhythmverse.co, saved with tools/RvQuery on 2026-12-19. If the site changes its API, these
    /// stay as they were; save new ones next to them and add tests, so both shapes keep parsing.
    /// </summary>
    public class RealResponseTests
    {
        private static SongPage IronMaidenDrums() =>
            RhythmverseParser.ParseSongPage(ParserTests.Fixture("search-iron-maiden-drums.real.json"), 1, 10);

        [Fact]
        public void A_real_search_parses_every_row()
        {
            var page = IronMaidenDrums();
            Assert.Equal(153, page.TotalFiltered);
            Assert.Equal(207423, page.TotalAvailable);
            Assert.Equal(10, page.Songs.Count);
            Assert.True(page.HasMore);
            Assert.All(page.Songs, song =>
            {
                Assert.Matches(new Regex("^[0-9a-f]{32}$"), song.FileId);
                Assert.Equal("Iron Maiden", song.Artist.Substring(0, 11));
                Assert.NotEqual("", song.Title);
                Assert.NotEqual("", song.Charter);
                Assert.NotNull(song.Difficulty("drums")); // searched with instrument=drums
                Assert.StartsWith("https://rhythmverse.co/songfile/", song.DetailUrl);
            });
        }

        [Fact]
        public void A_real_record_maps_its_charter_links_hashes_and_difficulties()
        {
            var song = IronMaidenDrums().Songs.Single(s => s.FileId == "cab2fe2ee02f494a808a3ed04c5cfaf6");
            Assert.Equal("Blood Brothers", song.Title);
            Assert.Equal("NoobSalad", song.Charter);         // charter is null; the author object's name
            Assert.Equal("noobsalad", song.Uploader);
            Assert.Equal("rb3xbox", song.GameFormat);
            Assert.True(song.IsCon);
            Assert.Equal("rhythmverse:cab2fe2ee02f494a808a3ed04c5cfaf6", song.Key);
            Assert.Equal(42606592, song.SizeBytes);
            Assert.Equal(5, song.Difficulty("drums"));
            Assert.Equal(-1, song.Difficulty("proguitar"));
            Assert.Null(song.Difficulty("keys"));
            Assert.False(song.Difficulties.ContainsKey("ficulties")); // the "difficulties" object isn't a diff_ field
            Assert.Equal("https://rhythmverse.co/songfile/cab2fe2ee02f494a808a3ed04c5cfaf6", song.DetailUrl);
            Assert.Equal("https://rhythmverse.co/download/cab2fe2ee02f494a808a3ed04c5cfaf6", song.DownloadPageUrl);
            Assert.Equal("https://rhythmverse.co/download_file/noobsalad/cab2fe2ee02f494a808a3ed04c5cfaf6/BloodBrothers_rb3con", song.DownloadUrl);
            Assert.Equal("6a6fad146f33a19f0f3632b80a0fa912", song.GameFileHash);
            Assert.Equal("2026-08-07 08:13:14", song.FileUpdated);
            Assert.StartsWith("https://rhythmverse.co/assets/album_art/", song.AlbumArtUrl);
            Assert.False(song.IsExternal);
        }

        [Fact]
        public void Clone_hero_files_are_not_cons()
        {
            var songs = IronMaidenDrums().Songs;
            Assert.All(songs.Where(s => s.GameFormat == "ch"), s => Assert.False(s.IsCon));
        }

        [Fact]
        public void Google_drive_files_are_flagged_external()
        {
            var external = IronMaidenDrums().Songs.Where(s => s.IsExternal).ToList();
            Assert.NotEmpty(external);
            Assert.All(external, s => Assert.StartsWith("https://drive.google.com/", s.ExternalUrl));
        }

        [Fact]
        public void A_real_browse_by_downloads_comes_back_sorted()
        {
            var page = RhythmverseParser.ParseSongPage(ParserTests.Fixture("browse-top-downloads.real.json"), 1, 5);
            Assert.Equal(5, page.Songs.Count);
            var downloads = page.Songs.Select(s => s.Downloads ?? 0).ToList();
            Assert.Equal(downloads.OrderByDescending(d => d), downloads);
        }

        [Fact]
        public void A_real_empty_search_is_songs_false()
        {
            var page = RhythmverseParser.ParseSongPage(ParserTests.Fixture("no-results.real.json"), 1, 25);
            Assert.Empty(page.Songs);
            Assert.Equal(207423, page.TotalAvailable);
        }

        [Fact]
        public void The_real_dictionary_has_filter_labels_and_yargs_instruments()
        {
            var dictionary = RhythmverseParser.ParseDictionary(ParserTests.Fixture("dictionary.real.json"));
            Assert.Equal("Drums", dictionary.Instruments["drums"]);
            Assert.Equal("Metal", dictionary.Labels("genre")["metal"]);
            Assert.Equal("Expert", dictionary.Labels("difficulties")["x"]);
            Assert.Contains("drums", dictionary.YargInstruments);
            Assert.Equal("YARG", dictionary.GameFormats["yarg"]);
            Assert.Empty(dictionary.Labels("no_such_filter"));
        }

        [Fact]
        public void The_real_filters_list_names_the_instrument_filter()
        {
            var data = RhythmverseParser.ParseData(ParserTests.Fixture("filters.real.json"));
            Assert.Equal("select2", (string) data["types"]["instrument"]);
        }
    }
}
