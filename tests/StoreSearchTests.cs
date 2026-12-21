using Xunit;
using YargSongBrowser.Browse;

namespace YargSongBrowser.Tests
{
    public class StoreSearchTests
    {
        [Theory]
        [InlineData("iron maiden", "iron maiden")]
        [InlineData("  trooper ;", "trooper")]
        [InlineData("artist:\"Iron Maiden\";", "Iron Maiden")]
        [InlineData("artist:\"Iron Maiden\";trooper", "trooper")]
        [InlineData("source:\"rb3\";", "")]
        [InlineData("year:1984;genre:metal;aces high", "aces high")]
        [InlineData("prodrums:5;", "")]
        [InlineData("title:Wish You Were Here;album:\"Some Album\"", "Wish You Were Here")]
        [InlineData("album:\"Black Holes and Revelations\";artist:Muse", "Muse")]
        [InlineData("Re: Stacks", "Re: Stacks")]
        [InlineData("", "")]
        [InlineData(null, "")]
        public void TheStoresGetTheWordsAndTheSongsNameFilters(string query, string expected) =>
            Assert.Equal(expected, StoreSearch.FromLibraryQuery(query));
    
        [Theory]
        [InlineData("Muse", "Knights of Cydonia", "Knights of Cydonia")]
        [InlineData("U2", "Up", "U2 Up")]
        [InlineData("Muse", "  ", "Muse")]
        public void OtherChartsAreSearchedByTitle(string artist, string title, string expected) =>
            Assert.Equal(expected, StoreSearch.ForOtherCharts(artist, title));
    }
}
