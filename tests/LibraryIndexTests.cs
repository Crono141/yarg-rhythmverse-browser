using System.Linq;
using Xunit;
using YargSongBrowser.Browse;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Tests
{
    public class LibraryIndexTests
    {
        private static readonly LibraryIndex Library = LibraryIndex.Build(new[]
        {
            ("Nightwish", "Dark Chest of Wonders", "EchoOfMystery"),
            ("Nightwish", "Bless the Child (2x Bass Pedal)", "EchoOfMystery"),
            ("Guns N' Roses", "Sweet Child O' Mine", "Harmonix"),
            ("Beyoncé", "Halo", ""),
            ("", "No Artist", "x"),
        });

        private static SongFile S(string artist, string title, string charter = "") =>
            new SongFile { Source = "t", FileId = title, Artist = artist, Title = title, Charter = charter };

        [Fact]
        public void SameChartNeedsTitleAndCharter()
        {
            Assert.Equal(LibraryState.SameChart, Library.Find(S("Nightwish", "Dark Chest of Wonders", "EchoOfMystery")));
            Assert.Equal(LibraryState.SameChart, Library.Find(S("guns n roses", "Sweet Child o' Mine", "harmonix")));
            Assert.Equal(LibraryState.OtherChart, Library.Find(S("Guns N' Roses", "Sweet Child O' Mine", "Farottone")));
        }

        [Fact]
        public void BracketedVariantsAreTheSameSongButNotTheSameChart()
        {
            Assert.Equal(LibraryState.OtherChart, Library.Find(S("Nightwish", "Bless the Child", "EchoOfMystery")));
            Assert.Equal(LibraryState.OtherChart, Library.Find(S("Nightwish", "Dark Chest of Wonders (2x Bass Pedal)", "EchoOfMystery")));
            Assert.Equal(LibraryState.SameChart, Library.Find(S("Nightwish", "Bless the Child (2x Bass Pedal)", "EchoOfMystery")));
        }

        [Fact]
        public void AccentsAndUnknownsAreHandled()
        {
            Assert.Equal(LibraryState.SameChart, Library.Find(S("Beyonce", "Halo")));
            Assert.Equal(LibraryState.None, Library.Find(S("Nightwish", "Nemo")));
            Assert.Equal(LibraryState.None, Library.Find(S("", "No Artist", "x")));
            Assert.Equal(4, Library.Count);
            Assert.Equal(LibraryState.None, LibraryIndex.Empty.Find(S("Nightwish", "Dark Chest of Wonders")));
        }

        [Fact]
        public void RowsShowWhatTheLibraryHas()
        {
            var song = S("Nightwish", "Dark Chest of Wonders");
            Assert.Equal(RowAction.Installed, SongRow.Action(song, null, null, LibraryState.SameChart));
            Assert.Equal(RowAction.OtherChartInLibrary, SongRow.Action(song, null, null, LibraryState.OtherChart));
            Assert.Equal("Other Chart in Library", SongRow.Status(RowAction.OtherChartInLibrary, null));
            Assert.Equal(RowAction.Download, SongRow.Action(song, null, null, LibraryState.None));
        }

        [Fact]
        public async System.Threading.Tasks.Task HidingSongsYouHaveLeavesTheRestAndCountsThem()
        {
            var results = new BrowseResults();
            var source = new FakeSourceForLibrary();
            await results.SearchAsync(source, new SearchQuery { Text = "nightwish", Sort = SongSort.Title });
            Assert.Equal(3, results.Visible.Count);
            results.Exclude = s => Library.Find(s) != LibraryState.None;
            results.Refilter();
            Assert.Equal(new[] { "Nemo" }, results.Visible.Select(s => s.Title));
            Assert.Equal(2, results.ExcludedCount);
        }

        private sealed class FakeSourceForLibrary : ISongSource
        {
            public string Id => "t";
            public string Name => "Test";
            public System.Threading.Tasks.Task<SongPage> SearchAsync(SearchQuery query, System.Threading.CancellationToken cancel = default) =>
                System.Threading.Tasks.Task.FromResult(new SongPage
                {
                    Songs = { S("Nightwish", "Nemo"), S("Nightwish", "Dark Chest of Wonders", "EchoOfMystery"), S("Nightwish", "Bless the Child", "Other") },
                    Page = 1, Records = 25, TotalFiltered = 3,
                });
            public bool CanBrowseBy(SongSort sort, bool descending) => true;
            public System.Threading.Tasks.Task<byte[]> GetAlbumArtAsync(SongFile song, System.Threading.CancellationToken cancel = default) =>
                System.Threading.Tasks.Task.FromResult<byte[]>(null);
            public System.Threading.Tasks.Task DownloadAsync(SongFile song, string destination, System.IProgress<(long Bytes, long? Total)> progress, System.Threading.CancellationToken cancel) =>
                throw new System.NotSupportedException();
        }
    }
}
