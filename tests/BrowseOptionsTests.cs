using System.Linq;
using Xunit;
using YargSongBrowser.Browse;
using YargSongBrowser.Sources;
using YargSongBrowser.Sources.Rhythmverse;

namespace YargSongBrowser.Tests
{
    public class BrowseOptionsTests
    {
        [Fact]
        public void FullBandIsTheDefaultAndNeedsAllFourParts()
        {
            var parts = BrowseOptions.FindParts("no such id");
            Assert.Equal(BrowseOptions.FullBandId, parts.Id);
            Assert.Equal(new[] { "guitar", "bass", "drums", "vocals" }, parts.Instruments);
            Assert.Null(parts.Single);
            Assert.False(parts.RequiresKeys);
        }

        [Fact]
        public void KeysToggleSwapsFullBandWithAndWithoutKeys()
        {
            Assert.Equal(BrowseOptions.FullBandKeysId, BrowseOptions.ToggleKeys(BrowseOptions.FullBandId));
            Assert.Equal(BrowseOptions.FullBandId, BrowseOptions.ToggleKeys(BrowseOptions.FullBandKeysId));
            Assert.Equal(BrowseOptions.FullBandKeysId, BrowseOptions.ToggleKeys("drums"));
            Assert.True(BrowseOptions.FindParts(BrowseOptions.FullBandKeysId).RequiresKeys);
        }

        [Fact]
        public void FullBandBecomesOneInstrumentFieldPerPart()
        {
            var query = BrowseOptions.Query(" maiden ", SongSort.Artist, BrowseOptions.FullBandKeysId, 25);
            var form = RhythmverseClient.BuildForm(query).Select(p => p.Key + "=" + p.Value).ToList();
            Assert.Equal(new[] { "instrument[]=guitar", "instrument[]=bass", "instrument[]=drums", "instrument[]=vocals", "instrument[]=keys" },
                form.Where(f => f.StartsWith("instrument")));
            Assert.Contains("text=maiden", form);
            Assert.Contains("sort[0][sort_by]=artist", form);
        }

        [Fact]
        public void OneInstrumentIsAPlainFieldAndAnyHasNone()
        {
            var drums = RhythmverseClient.BuildForm(BrowseOptions.Query("", SongSort.Newest, "drums", 25));
            Assert.Contains(drums, p => p.Key == "instrument" && p.Value == "drums");
            var any = RhythmverseClient.BuildForm(BrowseOptions.Query("", SongSort.Newest, "any", 25));
            Assert.DoesNotContain(any, p => p.Key.StartsWith("instrument"));
        }

        [Fact]
        public void EverySortIsListedOnce()
        {
            Assert.Equal(System.Enum.GetValues(typeof(SongSort)).Length, BrowseOptions.Sorts.Select(s => s.Sort).Distinct().Count());
            Assert.Equal(0, BrowseOptions.SortIndex(SongSort.MostDownloaded));
        }
    }
}
