using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using YargSongBrowser.Browse;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Tests
{
    /// <summary>Browsing one store, searching every store in its own section (Crono141, 2026-12-20).</summary>
    public class StoreResultsTests
    {
        private sealed class Store : ISongSource
        {
            public readonly List<SearchQuery> Requests = new List<SearchQuery>();
            private readonly bool _newestOnly;
            public Store(string id, bool newestOnly = false) { Id = id; _newestOnly = newestOnly; }
            public string Id { get; }
            public string Name => Id.ToUpperInvariant();

            public Task<SongPage> SearchAsync(SearchQuery query, CancellationToken cancel = default)
            {
                Requests.Add(query);
                var songs = Enumerable.Range(1, 2).Select(i => new SongFile
                {
                    Source = Id, FileId = $"{query.Page}-{i}", Title = $"{Id} song {query.Page}-{i}", Artist = "A", FileUpdated = $"2026-12-0{9 - query.Page} 00:00:0{i}",
                }).ToList();
                return Task.FromResult(new SongPage { Songs = songs, Page = query.Page, Records = 2, Returned = 2, TotalFiltered = 6 });
            }

            public bool CanBrowseBy(SongSort sort, bool descending) => !_newestOnly || (sort == SongSort.Newest && descending);
            public Task<byte[]> GetAlbumArtAsync(SongFile song, CancellationToken cancel = default) => Task.FromResult<byte[]>(null);
            public Task DownloadAsync(SongFile song, string destination, IProgress<(long Bytes, long? Total)> progress, CancellationToken cancel) =>
                throw new NotSupportedException();
        }

        private static SearchQuery Query(string text, ISongSource store) =>
            BrowseOptions.Query(text, SongSort.Artist, "", 25, reverse: false, store: store);

        [Fact]
        public async Task Browsing_lists_the_chosen_store_only()
        {
            var rv = new Store("rv");
            var encore = new Store("encore", newestOnly: true);
            var results = new StoreResults();
            await results.Start("", encore, new ISongSource[] { rv, encore }, s => Query("", s));
            Assert.False(results.Searching);
            Assert.Single(results.Active);
            Assert.Same(encore, results.Active[0].Source);
            Assert.Empty(rv.Requests);
            Assert.Equal(SongSort.Newest, encore.Requests[0].Sort); // Artist can't be browsed on a newest-only store
        }

        [Fact]
        public async Task A_search_asks_every_store_and_each_pages_on_its_own()
        {
            var rv = new Store("rv");
            var encore = new Store("encore", newestOnly: true);
            var results = new StoreResults();
            int before = results.SearchNumber;
            await results.Start("maiden", rv, new ISongSource[] { rv, encore }, s => Query("maiden", s));
            Assert.True(results.Searching);
            Assert.Equal(new[] { "rv", "encore" }, results.Active.Select(l => l.Source.Id));
            Assert.Equal(SongSort.Artist, encore.Requests[0].Sort); // a search is sorted by the browser, any sort goes
            Assert.Equal(12, results.TotalFiltered);
            Assert.True(results.SearchNumber > before);

            int version = results.Version;
            await results.Active[1].LoadMoreAsync();
            Assert.Equal(2, encore.Requests.Count);
            Assert.Single(rv.Requests); // the other store's section isn't touched
            Assert.Equal(4, results.Active[1].Visible.Count);
            Assert.NotEqual(version, results.Version);
        }

        [Fact]
        public async Task Filters_reach_every_store_list()
        {
            var rv = new Store("rv");
            var encore = new Store("encore");
            var results = new StoreResults { Exclude = s => s.FileId == "1-1" };
            await results.Start("maiden", rv, new ISongSource[] { rv, encore }, s => Query("maiden", s));
            Assert.All(results.Active, l => Assert.Equal(new[] { "1-2" }, l.Visible.Select(s => s.FileId)));
            Assert.Equal(2, results.ExcludedCount);
        }

        [Fact]
        public void Sorts_and_reverse_follow_what_the_browsed_store_can_do()
        {
            var encore = new Store("encore", newestOnly: true);
            Assert.True(BrowseOptions.SortAvailable(SongSort.Newest, false, encore));
            Assert.False(BrowseOptions.SortAvailable(SongSort.Artist, false, encore));
            Assert.True(BrowseOptions.SortAvailable(SongSort.Artist, true, encore));
            Assert.Equal(SongSort.Newest, BrowseOptions.EffectiveSort(SongSort.MostDownloaded, false, encore));
            Assert.False(BrowseOptions.ReverseAvailable(SongSort.Newest, false, encore));
            Assert.Null(BrowseOptions.Query("", SongSort.Newest, "", 25, reverse: true, store: encore).Descending);
            Assert.True(BrowseOptions.Query("x", SongSort.Newest, "", 25, reverse: true, store: encore).Descending == false);
        }

        private static SongFile S(string store, string id, string artist, long? downloads = null) =>
            new SongFile { Source = store, FileId = id, Title = id, Artist = artist, Downloads = downloads };

        [Fact]
        public void A_search_shows_every_store_in_one_sorted_list()
        {
            var rv = new[] { S("rv", "1", "Abba"), S("rv", "2", "Metallica"), S("rv", "3", "Toto") };
            var ce = new[] { S("ce", "a", "Blondie"), S("ce", "b", "Megadeth"), S("ce", "c", "Zappa") };
            var merged = StoreResults.Merge(new[] { rv, ce }, SongSort.Artist, descending: false);
            Assert.Equal(new[] { "1", "a", "b", "2", "3", "c" }, merged.Select(s => s.FileId));
        }

        [Fact]
        public void A_store_without_the_counts_is_dealt_in_between_in_its_own_order()
        {
            // Sorting by downloads: Chorus Encore keeps none, so its songs (in its best-match order) come one after each
            // counted song instead of all landing at the end.
            var rv = new[] { S("rv", "1", "A", 900), S("rv", "2", "B", 500), S("rv", "3", "C", 20) };
            var ce = new[] { S("ce", "a", "X"), S("ce", "b", "Y"), S("ce", "c", "Z"), S("ce", "d", "W") };
            var merged = StoreResults.Merge(new[] { rv, ce }, SongSort.MostDownloaded, descending: true);
            Assert.Equal(new[] { "1", "a", "2", "b", "3", "c", "d" }, merged.Select(s => s.FileId));
        }

        [Fact]
        public async Task More_asks_every_store_with_more_for_its_next_page()
        {
            var rv = new Store("rv");
            var encore = new Store("encore");
            var results = new StoreResults();
            await results.Start("maiden", rv, new ISongSource[] { rv, encore }, s => Query("maiden", s));
            Assert.Equal(4, results.Visible.Count);
            Assert.True(results.HasMore);
            await results.LoadMoreAsync();
            Assert.Equal(2, rv.Requests.Count);
            Assert.Equal(2, encore.Requests.Count);
            Assert.Equal(8, results.Visible.Count);
        }
    }
}
