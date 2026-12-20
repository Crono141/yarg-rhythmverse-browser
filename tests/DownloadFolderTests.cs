using System.IO;
using Xunit;
using YargSongBrowser.Downloads;

namespace YargSongBrowser.Tests
{
    public class DownloadFolderTests
    {
        [Fact]
        public void DefaultIsUnderHomeOnLinuxAndDocumentsOnWindows()
        {
            Assert.Equal(Path.Combine("/home/player", "YARG Songs", "Downloads"),
                DownloadFolderRules.DefaultFolder(false, "/home/player", "/home/player/Documents"));
            Assert.Equal(Path.Combine("/docs", "YARG Songs", "Downloads"),
                DownloadFolderRules.DefaultFolder(true, "/home", "/docs"));
        }

        [Theory]
        [InlineData("/home/player/Songs", "/home/player/Songs")]
        [InlineData("  /home/player/Songs/  ", "/home/player/Songs")]
        [InlineData("\"/home/player/My Songs\"", "/home/player/My Songs")]
        [InlineData("'/home/player/My Songs'", "/home/player/My Songs")]
        [InlineData("~/Songs", "/home/player/Songs")]
        [InlineData("~", "/home/player")]
        [InlineData("/home/player/a/../Songs", "/home/player/Songs")]
        [InlineData("/", "/")]
        public void NormalizeMakesFullPaths(string input, string expected)
        {
            Assert.Equal(expected, DownloadFolderRules.Normalize(input, "/home/player"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("\"\"")]
        [InlineData("Songs")]
        [InlineData("relative/path")]
        public void NormalizeRejectsEmptyAndRelative(string input)
        {
            Assert.Null(DownloadFolderRules.Normalize(input, "/home/player"));
        }

        [Theory]
        [InlineData("/songs", "/songs", true)]
        [InlineData("/songs/", "/songs", true)]
        [InlineData("/songs/Downloads", "/songs", true)]
        [InlineData("/songs/Downloads", "/songs/", true)]
        [InlineData("/songs2", "/songs", false)]
        [InlineData("/so", "/songs", false)]
        [InlineData("/anything", "/", true)]
        [InlineData("/Songs/Downloads", "/songs", false)]
        public void SameOrInsideOnLinux(string path, string root, bool expected)
        {
            Assert.Equal(expected, DownloadFolderRules.IsSameOrInside(path, root, ignoreCase: false));
        }

        [Fact]
        public void SameOrInsideIgnoresCaseOnWindows()
        {
            Assert.True(DownloadFolderRules.IsSameOrInside(@"C:\Users\Player\YARG Songs\Downloads", @"c:\users\player\yarg songs", ignoreCase: true));
            Assert.False(DownloadFolderRules.IsSameOrInside(@"C:\Users\Player\YARG Songs2", @"C:\Users\Player\YARG Songs", ignoreCase: true));
        }

        [Fact]
        public void PrepareCreatesTheFolderAndLeavesNothingBehind()
        {
            string root = DownloadTests.NewFolder();
            string folder = Path.Combine(root, "a", "b");
            try
            {
                Assert.Null(DownloadFolderRules.Prepare(folder));
                Assert.True(Directory.Exists(folder));
                Assert.Empty(Directory.GetFileSystemEntries(folder));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Fact]
        public void PrepareReportsAFileInTheWay()
        {
            string root = DownloadTests.NewFolder();
            string file = Path.Combine(root, "taken");
            File.WriteAllText(file, "x");
            try
            {
                Assert.NotNull(DownloadFolderRules.Prepare(file));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Fact]
        public void SamePathIgnoresTrailingSeparatorAndEmptyValues()
        {
            Assert.True(DownloadFolderRules.SamePath("/home/p/YARG Songs/Downloads/", "/home/p/YARG Songs/Downloads", ignoreCase: false));
            Assert.False(DownloadFolderRules.SamePath("/home/p/YARG Songs/downloads", "/home/p/YARG Songs/Downloads", ignoreCase: false));
            Assert.True(DownloadFolderRules.SamePath(@"C:\Users\P\Songs", @"c:\users\p\songs\", ignoreCase: true));
            Assert.False(DownloadFolderRules.SamePath("/home/p/Songs/Downloads", "/home/p/Songs", ignoreCase: false));
            Assert.False(DownloadFolderRules.SamePath("", "/home/p/Songs", ignoreCase: false));
            Assert.False(DownloadFolderRules.SamePath(null, null, ignoreCase: false));
        }
    }
}
