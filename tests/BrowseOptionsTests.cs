using System.Linq;
using Xunit;
using YargSongBrowser.Browse;
using YargSongBrowser.Sources;
using YargSongBrowser.Sources.Rhythmverse;

namespace YargSongBrowser.Tests
{
    public class BrowseOptionsTests
    {
        [Theory]
        [InlineData("guitar,bass,drums,vocals", "guitar,bass,drums,vocals", "Full Band")]
        [InlineData("fullband", "guitar,bass,drums,vocals", "Full Band")]
        [InlineData("fullband+keys", "guitar,bass,drums,vocals,keys", "Full Band + Keys")]
        [InlineData("any", "", "Any Parts")]
        [InlineData("", "", "Any Parts")]
        [InlineData("drums", "drums", "Drums")]
        [InlineData("bass, guitar", "guitar,bass", "Guitar + Bass")]
        [InlineData("guitar,nonsense", "guitar", "Guitar")]
        public void PartsParseOldAndNewConfigs(string config, string parsed, string label)
        {
            Assert.Equal(parsed, string.Join(",", BrowseOptions.ParseParts(config)));
            Assert.Equal(label, BrowseOptions.PartsLabel(config));
        }

        [Theory]
        [InlineData("fullband+keys", "Full Band + Keys")]
        [InlineData("bass, guitar", "Guitar + Bass")]
        [InlineData("guitar,bass,drums,keys", "4 Parts")]
        public void PopupEntriesGetAShortPartsLabel(string config, string label) =>
            Assert.Equal(label, BrowseOptions.PartsShort(config));

        [Fact]
        public void TogglingAddsAndRemovesParts()
        {
            string config = BrowseOptions.TogglePart(BrowseOptions.FullBand, "drums");
            Assert.Equal("guitar,bass,vocals", config);
            Assert.Equal(BrowseOptions.FullBand, BrowseOptions.TogglePart(config, "drums"));
            Assert.Equal("guitar,bass,drums,vocals,keys", BrowseOptions.ToggleKeys(BrowseOptions.FullBand));
            Assert.Equal(BrowseOptions.FullBand, BrowseOptions.ToggleKeys("guitar,bass,drums,vocals,keys"));
            Assert.Equal("drums", BrowseOptions.SinglePart("drums"));
            Assert.Null(BrowseOptions.SinglePart(BrowseOptions.FullBand));
        }

        [Fact]
        public void PartsBecomeOneInstrumentFieldEach()
        {
            var query = BrowseOptions.Query(" maiden ", SongSort.Artist, "guitar,bass,drums,vocals,keys", 25);
            var form = RhythmverseClient.BuildForm(query).Select(p => p.Key + "=" + p.Value).ToList();
            Assert.Equal(new[] { "instrument[]=guitar", "instrument[]=bass", "instrument[]=drums", "instrument[]=vocals", "instrument[]=keys" },
                form.Where(f => f.StartsWith("instrument")));
            Assert.Contains("text=maiden", form);
            Assert.Contains("sort[0][sort_by]=artist", form);

            var drums = RhythmverseClient.BuildForm(BrowseOptions.Query("", SongSort.Newest, "drums", 25));
            Assert.Contains(drums, p => p.Key == "instrument" && p.Value == "drums");
            var any = RhythmverseClient.BuildForm(BrowseOptions.Query("", SongSort.Newest, "", 25));
            Assert.DoesNotContain(any, p => p.Key.StartsWith("instrument"));
        }

        [Fact]
        public void MostThankedIsForSearchesOnly()
        {
            Assert.True(BrowseOptions.SortAvailable(SongSort.MostThanked, searching: true));
            Assert.False(BrowseOptions.SortAvailable(SongSort.MostThanked, searching: false));
            Assert.True(BrowseOptions.SortAvailable(SongSort.Artist, searching: false));

            // Browsing with Most Thanked asks for Most Downloaded; searching keeps it, and the server is asked for downloads.
            Assert.Equal(SongSort.MostDownloaded, BrowseOptions.Query("", SongSort.MostThanked, "", 25).Sort);
            var search = BrowseOptions.Query("maiden", SongSort.MostThanked, "", 100);
            Assert.Equal(SongSort.MostThanked, search.Sort);
            Assert.True(search.IsDescending);
            Assert.Contains(RhythmverseClient.BuildForm(search), p => p.Key == "sort[0][sort_by]" && p.Value == "downloads");
        }

        [Fact]
        public void SearchesAskForAHundredAtOnce()
        {
            Assert.Equal(100, BrowseOptions.PageSizeFor("maiden", 25));
            Assert.Equal(25, BrowseOptions.PageSizeFor("  ", 25));
        }

        [Fact]
        public void ReversingRunsEachSortTheOtherWay()
        {
            var artistZA = BrowseOptions.Query("", SongSort.Artist, "", 25, reverse: true);
            Assert.True(artistZA.IsDescending);
            Assert.Contains(RhythmverseClient.BuildForm(artistZA), p => p.Key == "sort[0][sort_order]" && p.Value == "DESC");
            Assert.False(BrowseOptions.Query("", SongSort.MostDownloaded, "", 25, reverse: true).IsDescending);
            Assert.Null(BrowseOptions.Query("", SongSort.Artist, "", 25).Descending);

            Assert.Equal("Z-A", BrowseOptions.Direction(SongSort.Artist, true));
            Assert.Equal("Longest First", BrowseOptions.Direction(SongSort.Length, true));
            Assert.Equal("Oldest First", BrowseOptions.Direction(SongSort.ReleaseDate, false));
            Assert.Equal("Fewest First", BrowseOptions.Direction(SongSort.MostThanked, false));
        }

        [Fact]
        public void EverySortIsListedOnce()
        {
            Assert.Equal(System.Enum.GetValues(typeof(SongSort)).Length, BrowseOptions.Sorts.Select(s => s.Sort).Distinct().Count());
            Assert.Equal(0, BrowseOptions.SortIndex(SongSort.MostDownloaded));
        }
    }
}
