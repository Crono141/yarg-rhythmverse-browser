using System.IO;
using System.Linq;
using Xunit;
using YargSongBrowser.Browse;
using YargSongBrowser.Downloads;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Tests
{
    public class BadSongsTests
    {
        private static string Fixture(string name) => File.ReadAllText(Path.Combine("fixtures", name));

        [Fact]
        public void AnEncryptedConIsTracedToItsDownloadFolder()
        {
            // Real output of YARG's scanner on the most-downloaded Sweet Child o' Mine CON (paths made neutral).
            var bad = BadSongsFile.Parse(Fixture("badsongs-encrypted-con.real.txt"));
            var (path, reason) = bad.Single();
            Assert.EndsWith("far_sweetchildomine2_rb3con - far_sweetchildomine2", path);
            Assert.Equal("Mogg file uses unsupported encryption", reason);
            Assert.Equal(reason, BadSongsFile.ReasonFor(bad, "/songs/Downloads/Guns N' Roses - Sweet Child o' Mine [Farottone]"));
            Assert.Null(BadSongsFile.ReasonFor(bad, "/songs/Downloads/Guns N' Roses - Sweet Child o' Mine [Someone Else]"));
            Assert.Equal("its audio is encrypted", BadSongsFile.Short(reason));
        }

        [Fact]
        public void OtherReasonsAndSeveralEntries()
        {
            var bad = BadSongsFile.Parse(Fixture("badsongs-no-notes.real.txt"));
            Assert.Equal("No notes found", bad.Single().Reason);
            Assert.Equal("it has no notes", BadSongsFile.Short(bad.Single().Reason));

            var two = BadSongsFile.Parse("Total Errors: 2\n\n/a/x/song.ini\nMultiple sub files or directories that share the same name found in this location.\nYou must rename or remove all duplicates before they will be processed.\n\n/a/y/notes.mid\nNo audio accompanying the chart file\n\n");
            Assert.Equal(2, two.Count);
            Assert.StartsWith("Multiple sub files", two[0].Reason);
            Assert.EndsWith("will be processed.", two[0].Reason);
            Assert.Equal("it has no audio", BadSongsFile.Short(two[1].Reason));
            Assert.Empty(BadSongsFile.Parse(""));
        }

        [Fact]
        public void ARejectedDownloadShowsCantPlay()
        {
            var song = new SongFile { Source = "t", FileId = "a", Title = "Sweet Child o' Mine" };
            var installed = new InstalledSong { Folder = "/x", Record = InstallRecord.For(song, PayloadKind.Con, System.DateTime.UtcNow) };
            Assert.Equal(RowAction.CantPlay, SongRow.Action(song, null, installed, LibraryState.None, cantPlay: true));
            Assert.Equal(RowAction.Installed, SongRow.Action(song, null, installed));
            Assert.Equal("Can't Play", SongRow.Status(RowAction.CantPlay, null));
        }
    }
}
