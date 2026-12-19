using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using YargSongBrowser.Browse;
using YargSongBrowser.Downloads;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Tests
{
    public class BrowseTests
    {
        /// <summary>A source serving fixed pages; a page can be held back until released, to test overlapping searches.</summary>
        private sealed class FakeSource : ISongSource
        {
            public readonly List<SearchQuery> Requests = new List<SearchQuery>();
            public Func<SearchQuery, SongPage> Pages = q => new SongPage();
            public TaskCompletionSource<bool> Hold;

            public string Id => "test";
            public string Name => "Test";

            public async Task<SongPage> SearchAsync(SearchQuery query, CancellationToken cancel = default)
            {
                lock (Requests) Requests.Add(query);
                if (Hold != null) await Hold.Task;
                cancel.ThrowIfCancellationRequested();
                return Pages(query);
            }

            public Task<byte[]> GetAlbumArtAsync(SongFile song, CancellationToken cancel = default) => Task.FromResult<byte[]>(null);

            public Task DownloadAsync(SongFile song, string destination, IProgress<(long Bytes, long? Total)> progress, CancellationToken cancel) =>
                throw new NotSupportedException();
        }

        private static SongFile Song(string id, bool? con = false) =>
            new SongFile { Source = "test", FileId = id, Title = "Song " + id, Artist = "Artist", IsCon = con, GameFormat = con == true ? "rb3xbox" : "ch" };

        private static SongPage Page(int page, long total, params SongFile[] songs) =>
            new SongPage { Songs = songs.ToList(), Page = page, Records = 3, TotalFiltered = total, Returned = songs.Length };

        [Fact]
        public async Task RanksPlayableFormatsFirstWithinEachPage()
        {
            var source = new FakeSource
            {
                Pages = q => q.Page == 1
                    ? Page(1, 6, Song("a", true), Song("b"), Song("c", true))
                    : Page(2, 6, Song("d", true), Song("e"), Song("f", null)),
            };
            var results = new BrowseResults();
            await results.SearchAsync(source, new SearchQuery { Records = 3 });
            Assert.Equal(new[] { "b", "a", "c" }, results.Visible.Select(s => s.FileId));
            Assert.True(results.HasMore);

            await results.LoadMoreAsync();
            // Page 1's rows stay where they were; page 2 is ranked on its own. Unknown format counts as playable.
            Assert.Equal(new[] { "b", "a", "c", "e", "f", "d" }, results.Visible.Select(s => s.FileId));
            Assert.False(results.HasMore);
            Assert.Equal(2, source.Requests.Last().Page);
        }

        [Fact]
        public async Task HidesConsAndCountsThem()
        {
            var source = new FakeSource { Pages = q => Page(1, 3, Song("a", true), Song("b"), Song("c", true)) };
            var results = new BrowseResults { HideCons = true };
            await results.SearchAsync(source, new SearchQuery());
            Assert.Equal(new[] { "b" }, results.Visible.Select(s => s.FileId));
            Assert.Equal(2, results.HiddenCount);

            int version = results.Version;
            results.HideCons = false;
            Assert.Equal(3, results.Visible.Count);
            Assert.True(results.Version > version);
            Assert.Single(source.Requests); // showing them again needs no new request
        }

        [Fact]
        public async Task ANewSearchDropsTheOldOnesAnswer()
        {
            var source = new FakeSource
            {
                Hold = new TaskCompletionSource<bool>(),
                Pages = q => Page(1, 1, Song(q.Text)),
            };
            var results = new BrowseResults();
            var first = results.SearchAsync(source, new SearchQuery { Text = "old" });
            var second = results.SearchAsync(source, new SearchQuery { Text = "new" });
            source.Hold.SetResult(true);
            await Task.WhenAll(first, second);

            Assert.Equal(new[] { "new" }, results.Visible.Select(s => s.FileId));
            Assert.False(results.Loading);
        }

        [Fact]
        public async Task ErrorsAreKeptForThePlayerAndRetried()
        {
            bool fail = true;
            var source = new FakeSource
            {
                Pages = q => fail ? throw new SourceException("Rhythmverse is down") : Page(1, 1, Song("a")),
            };
            var results = new BrowseResults();
            await results.SearchAsync(source, new SearchQuery());
            Assert.Equal("Rhythmverse is down", results.Error);
            Assert.Empty(results.Visible);
            Assert.False(results.Loading);

            fail = false;
            await results.RetryAsync();
            Assert.Null(results.Error);
            Assert.Single(results.Visible);
        }

        [Fact]
        public async Task AFailedNextPageIsAskedForAgainOnRetry()
        {
            bool fail = false;
            var source = new FakeSource
            {
                Pages = q => fail && q.Page == 2 ? throw new SourceException("timeout") : Page(q.Page, 9, Song("p" + q.Page)),
            };
            var results = new BrowseResults();
            await results.SearchAsync(source, new SearchQuery { Records = 3 });
            fail = true;
            await results.LoadMoreAsync();
            Assert.NotNull(results.Error);
            fail = false;
            await results.RetryAsync();
            await results.LoadMoreAsync(); // the retried page 2 said there's more; page 3 follows
            Assert.Equal(new[] { 1, 2, 2, 3 }, source.Requests.Select(r => r.Page));
        }

        [Fact]
        public async Task DuplicatesAcrossPagesAreShownOnce()
        {
            var source = new FakeSource { Pages = q => Page(q.Page, 6, Song("x"), Song("y" + q.Page)) };
            var results = new BrowseResults();
            await results.SearchAsync(source, new SearchQuery { Records = 3 });
            await results.LoadMoreAsync();
            Assert.Equal(new[] { "x", "y1", "y2" }, results.Visible.Select(s => s.FileId));
        }

        [Fact]
        public void LabelShowsDetailsAndEscapesTags()
        {
            var song = Song("a", true);
            song.Title = "<b>Bold</b>";
            song.Charter = "Farottone";
            song.SongLengthSeconds = 356;
            song.Difficulties["drums"] = 4;
            string label = SongRow.Label(song, "drums");
            Assert.Contains("<noparse><</noparse>b>Bold", label);
            Assert.Contains("Farottone", label);
            Assert.Contains("RB CON", label);
            Assert.Contains("5:56", label);
            Assert.Contains("Drums 4", label);

            song.Difficulties["guitar"] = -1;
            Assert.Contains("no guitar", SongRow.Label(song, "guitar"));
            Assert.DoesNotContain("Drums", SongRow.Label(song, null));
        }

        [Fact]
        public void ActionFollowsTheDownload()
        {
            var song = Song("a");
            Assert.Equal(RowAction.Download, SongRow.Action(song, null, null));
            Assert.Equal("Download", SongRow.Status(RowAction.Download, null));

            song.ExternalUrl = "https://drive.google.com/x";
            Assert.Equal(RowAction.OpenExternal, SongRow.Action(song, null, null));
            song.ExternalUrl = "";

            var installed = new InstalledSong { Folder = "/x", Record = InstallRecord.For(song, PayloadKind.Zip, DateTime.UtcNow) };
            Assert.Equal(RowAction.Installed, SongRow.Action(song, null, installed));
            Assert.Equal("In Library", SongRow.Status(RowAction.Installed, null));
        }
    }
}
