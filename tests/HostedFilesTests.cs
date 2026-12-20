using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using YargSongBrowser.Browse;
using YargSongBrowser.Sources;
using YargSongBrowser.Sources.FileHosts;

namespace YargSongBrowser.Tests
{
    public class HostedFilesTests
    {
        [Theory]
        [InlineData("https://drive.google.com/file/d/1UghD5alG_z_RIdGLZai0XVVKgNdPVNKq", HostKind.DriveFile, "1UghD5alG_z_RIdGLZai0XVVKgNdPVNKq", true)]
        [InlineData("https://drive.google.com/file/d/1UghD5alG_z_RIdGLZai0XVVKgNdPVNKq/view?usp=sharing", HostKind.DriveFile, "1UghD5alG_z_RIdGLZai0XVVKgNdPVNKq", true)]
        [InlineData("https://drive.google.com/open?id=1UghD5alG_z_RIdGLZai0XVVKgNdPVNKq", HostKind.DriveFile, "1UghD5alG_z_RIdGLZai0XVVKgNdPVNKq", true)]
        [InlineData("https://drive.google.com/drive/u/0/folders/1Y9NH4Xoy4MdtRkFuyIkWioWAjubkySQt", HostKind.DriveFolder, "1Y9NH4Xoy4MdtRkFuyIkWioWAjubkySQt", true)]
        [InlineData("https://drive.google.com/drive/folders/0BxwFbK1RPXa7UlRwa2YzOEpwSjg?resourcekey=0-JhdDsld7pTSBEf", HostKind.DriveFolder, "0BxwFbK1RPXa7UlRwa2YzOEpwSjg", false)]
        [InlineData("https://www.dropbox.com/s/vpgqkjfij7mtqvx/GoodThing_rb3con?dl=0", HostKind.Dropbox, "", true)]
        [InlineData("http://www.mediafire.com/file/mwj3ddpim3a465i/x", HostKind.None, "", false)]
        [InlineData("none", HostKind.None, "", false)]
        public void LinksAreRecognized(string url, HostKind kind, string id, bool downloadable)
        {
            var link = HostLink.Parse(url);
            Assert.Equal(kind, link.Kind);
            Assert.Equal(id, link.Id);
            Assert.Equal(downloadable, link.Downloadable);
        }

        [Theory]
        [InlineData("https://www.dropbox.com/s/abc/x?dl=0", "https://www.dropbox.com/s/abc/x?dl=1")]
        [InlineData("https://www.dropbox.com/scl/fi/abc/x?rlkey=k&dl=0", "https://www.dropbox.com/scl/fi/abc/x?rlkey=k&dl=1")]
        [InlineData("https://www.dropbox.com/s/abc/x", "https://www.dropbox.com/s/abc/x?dl=1")]
        public void DropboxLinksServeTheFile(string url, string direct) => Assert.Equal(direct, HostedDownloader.DropboxDirect(url));

        [Fact]
        public void ARealSharedFolderIsALooseChart()
        {
            var entries = HostedDownloader.ParseFolder(File.ReadAllText(Path.Combine("fixtures", "drive-folder-loose.real.html")));
            Assert.Equal(new[] { "album.jpg", "drums.ogg", "guitar.ogg", "notes.mid", "rhythm.ogg", "song.ini", "song.ogg" }, entries.Select(e => e.Name));
            Assert.All(entries, e => Assert.False(e.IsFolder));
            var (files, subfolder) = HostedDownloader.Choose(entries, "Run To The Hills");
            Assert.Equal(7, files.Count);
            Assert.Null(subfolder);
        }

        private static List<(string Id, string Name, bool IsFolder)> E(params (string Name, bool Folder)[] items) =>
            items.Select((x, i) => ("id" + i, x.Name, x.Folder)).ToList();

        [Fact]
        public void FoldersGiveOnePackageOrTheSongsEntry()
        {
            var one = HostedDownloader.Choose(E(("Aces High.zip", false)), "Aces High");
            Assert.Equal("Aces High.zip", one.Files.Single().Name);

            var con = HostedDownloader.Choose(E(("AcesHigh_rb3con", false), ("readme.txt", false)), "Aces High");
            Assert.Equal("AcesHigh_rb3con", con.Files.Single().Name);

            var pack = HostedDownloader.Choose(E(("Aces High.7z", false), ("Powerslave.7z", false)), "Aces High");
            Assert.Equal("Aces High.7z", pack.Files.Single().Name);

            var album = HostedDownloader.Choose(E(("01 - Aces High", true), ("02 - 2 Minutes to Midnight", true)), "Aces High");
            Assert.Null(album.Files);
            Assert.Equal("id0", album.Subfolder);

            var wrapper = HostedDownloader.Choose(E(("Iron Maiden - Something", true)), "Aces High");
            Assert.Equal("id0", wrapper.Subfolder);

            var unknown = HostedDownloader.Choose(E(("a.zip", false), ("b.zip", false)), "Aces High");
            Assert.Null(unknown.Files);
            Assert.Null(unknown.Subfolder);
        }

        [Fact]
        public void DrivesVirusWarningGivesTheConfirmedAddress()
        {
            const string page = "<html><body><form id=\"download-form\" action=\"https://drive.usercontent.google.com/download\" method=\"get\">" +
                                "<input type=\"submit\" value=\"Download anyway\"/>" +
                                "<input type=\"hidden\" name=\"id\" value=\"1abcDEF\">" +
                                "<input type=\"hidden\" name=\"export\" value=\"download\">" +
                                "<input type=\"hidden\" name=\"confirm\" value=\"t\">" +
                                "<input type=\"hidden\" name=\"uuid\" value=\"5f1e&amp;x\"></form></body></html>";
            Assert.Equal("https://drive.usercontent.google.com/download?id=1abcDEF&export=download&confirm=t&uuid=5f1e%26x",
                HostedDownloader.ConfirmUrl(page));
            Assert.Null(HostedDownloader.ConfirmUrl("<html>Quota exceeded</html>"));
        }

        [Fact]
        public void DriveChartsShowDownloadAndOtherHostsOpenLink()
        {
            var drive = new SongFile { Source = "t", FileId = "a", ExternalUrl = "https://drive.google.com/file/d/1UghD5alG_z_RIdGLZai0XVVKgNdPVNKq" };
            Assert.Equal(RowAction.Download, SongRow.Action(drive, null, null));
            var mediafire = new SongFile { Source = "t", FileId = "b", ExternalUrl = "http://www.mediafire.com/file/x/y" };
            Assert.Equal(RowAction.OpenExternal, SongRow.Action(mediafire, null, null));
        }
    }
}
