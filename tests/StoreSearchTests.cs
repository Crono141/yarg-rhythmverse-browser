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
        [InlineData("artist:\"Iron Maiden\";trooper", "Iron Maiden trooper")]
        [InlineData("source:\"rb3\";", "")]
        [InlineData("year:1984;genre:metal;aces high", "aces high")]
        [InlineData("prodrums:5;", "")]
        [InlineData("title:Wish You Were Here;album:\"Wish You Were Here\"", "Wish You Were Here Wish You Were Here")]
        [InlineData("Re: Stacks", "Re: Stacks")]
        [InlineData("", "")]
        [InlineData(null, "")]
        public void TheStoresGetTheWordsAndTheSongsNameFilters(string query, string expected) =>
            Assert.Equal(expected, StoreSearch.FromLibraryQuery(query));
    }
}
