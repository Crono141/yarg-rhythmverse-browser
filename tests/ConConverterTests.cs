using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;
using YargSongBrowser.Downloads;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Tests
{
    /// <summary>
    /// The CON external-processing hook: what the installer does with a CON
    /// when the colocated RbCon2Yarg library is present (fake converters
    /// here), when it fails, and when it is absent. Without the hook everything
    /// behaves exactly as before (covered by DownloadTests).
    /// </summary>
    public class ConConverterTests
    {
        private static string WriteTemp(byte[] bytes, string name = "payload.download")
        {
            string path = Path.Combine(DownloadTests.NewFolder(), name);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        /// <summary>A minimal payload the detector reads as a CON.</summary>
        private static byte[] ConBytes() => Encoding.ASCII.GetBytes("CON \x01\x02\x03\x04not really an STFS package");

        private static SongFile ConSong()
        {
            var song = DownloadTests.Song();
            song.FileName = "sweet_child_rb3con";
            return song;
        }

        private sealed class FakeConConverter : IConConverter
        {
            public bool Available { get; set; } = true;
            public bool AnyProcessed { get; set; } = true;
            public bool ThrowOnConvert;
            public bool WriteSongsTree = true;
            public int Calls;
            public List<string> Warnings = new List<string>();

            public ConConversion Convert(string conPath, string destination)
            {
                Calls++;
                if (WriteSongsTree)
                {
                    Directory.CreateDirectory(Path.Combine(destination, "songs", "song1", "gen"));
                    File.WriteAllText(Path.Combine(destination, "songs", "songs.dta"), "dta");
                    File.WriteAllText(Path.Combine(destination, "songs", "song1", "song1.mid"), "mid");
                    File.WriteAllText(Path.Combine(destination, "songs", "song1", "song1.mogg"), "ogg");
                    File.WriteAllText(Path.Combine(destination, "songs", "song1", "gen", "song1.milo_xbox"), "milo");
                }
                if (ThrowOnConvert) throw new ConConversionException("the library exploded");
                return new ConConversion { AnyProcessed = AnyProcessed, SongCount = 1, Warnings = Warnings };
            }
        }

        private static string TargetFolder(string root) =>
            Directory.GetDirectories(root).Single(d => !Path.GetFileName(d).StartsWith("."));

        [Fact]
        public void A_processed_con_is_installed_as_the_extracted_layout()
        {
            string root = DownloadTests.NewFolder();
            var fake = new FakeConConverter { Warnings = { "a soft warning" } };

            var result = new Installer(root, fake).Install(WriteTemp(ConBytes()), ConSong());

            Assert.Equal(PayloadKind.Con, result.Kind);
            string folder = TargetFolder(root);

            // the extracted layout is in place
            Assert.True(File.Exists(Path.Combine(folder, "songs", "songs.dta")));
            Assert.True(File.Exists(Path.Combine(folder, "songs", "song1", "song1.mid")));
            Assert.True(File.Exists(Path.Combine(folder, "songs", "song1", "song1.mogg")));
            Assert.True(File.Exists(Path.Combine(folder, "songs", "song1", "gen", "song1.milo_xbox")));

            // the CON itself was replaced; the folder root holds only the record
            Assert.Equal(new[] { InstallRecord.FileName },
                         Directory.GetFiles(folder).Select(Path.GetFileName));

            // the record says so
            var record = InstallRecord.Read(folder);
            Assert.NotNull(record);
            Assert.Equal(true, record.Converted);
            Assert.Equal(new[] { "a soft warning" }, record.ConversionWarnings);

            // and nothing was staged or leaked
            Assert.False(Directory.Exists(Path.Combine(root, Installer.StagingFolderName)));
            Assert.Equal(1, fake.Calls);
        }

        [Fact]
        public void A_con_that_needs_no_processing_is_stored_as_it_is()
        {
            string root = DownloadTests.NewFolder();
            var fake = new FakeConConverter { AnyProcessed = false };

            var result = new Installer(root, fake).Install(WriteTemp(ConBytes()), ConSong());

            string folder = TargetFolder(root);
            Assert.True(File.Exists(Path.Combine(folder, "sweet_child_rb3con")));
            Assert.False(Directory.Exists(Path.Combine(folder, "songs"))); // partial output cleaned up

            var record = InstallRecord.Read(folder);
            Assert.NotNull(record);
            Assert.Null(record.Converted);
            Assert.Null(record.ConversionWarnings);
        }

        [Fact]
        public void A_failing_conversion_degrades_to_storing_the_con()
        {
            string root = DownloadTests.NewFolder();
            var fake = new FakeConConverter { ThrowOnConvert = true }; // writes the tree, then throws

            var result = new Installer(root, fake).Install(WriteTemp(ConBytes()), ConSong());

            string folder = TargetFolder(root);
            Assert.True(File.Exists(Path.Combine(folder, "sweet_child_rb3con")));
            Assert.False(Directory.Exists(Path.Combine(folder, "songs"))); // the half-written tree is gone
            Assert.Null(InstallRecord.Read(folder).Converted);
        }

        [Fact]
        public void Without_a_hook_the_con_is_stored_as_it_is()
        {
            string root = DownloadTests.NewFolder();

            var result = new Installer(root).Install(WriteTemp(ConBytes()), ConSong());

            string folder = TargetFolder(root);
            Assert.True(File.Exists(Path.Combine(folder, "sweet_child_rb3con")));
            Assert.False(Directory.Exists(Path.Combine(folder, "songs")));
            Assert.Null(InstallRecord.Read(folder).Converted);
        }

        [Fact]
        public void TryLoad_reports_the_absent_library_without_throwing()
        {
            // When RbCon2Yarg.dll IS colocated (passed with -p:RbCon2YargDll),
            // this is covered by the end-to-end test below instead.
            if (File.Exists(Path.Combine(AppContext.BaseDirectory, RbCon2YargConverter.LibraryFileName)))
                return;

            // RbCon2Yarg.dll is not next to the test assembly: the hook must
            // switch itself off quietly. (In the plugin folder it is a manual
            // copy - docs/INSTALL.md.)
            var lines = new List<string>();
            RbCon2YargConverter converter = RbCon2YargConverter.TryLoad(lines.Add);
            Assert.Null(converter);
            Assert.Single(lines);
            Assert.Contains(RbCon2YargConverter.LibraryFileName, lines[0]);
        }

        [Fact]
        public void The_real_library_converts_a_con_end_to_end()
        {
            // Needs RbCon2Yarg.dll next to this test assembly (see the csproj's
            // conditional copy) and a sample CON. Both absent: skip.
            if (!File.Exists(Path.Combine(AppContext.BaseDirectory, RbCon2YargConverter.LibraryFileName)))
                return;
            string con = Environment.GetEnvironmentVariable("RBCON2YARG_SAMPLE_ENCRYPTED");
            if (con == null || !File.Exists(con)) return;

            RbCon2YargConverter converter = RbCon2YargConverter.TryLoad();
            Assert.NotNull(converter);
            Assert.True(converter.Available);

            string root = DownloadTests.NewFolder();
            InstallResult result = new Installer(root, converter).Install(con, ConSong());

            Assert.Equal(PayloadKind.Con, result.Kind);
            string folder = TargetFolder(root);
            Assert.True(File.Exists(Path.Combine(folder, "songs", "songs.dta")));
            var record = InstallRecord.Read(folder);
            Assert.NotNull(record);
            Assert.Equal(true, record.Converted);

            // the installed mogg matches the expected output's hash
            string mogg = Directory.GetFiles(Path.Combine(folder, "songs"), "*.mogg",
                                             SearchOption.AllDirectories).Single();
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                string hash = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(mogg)))
                    .Replace("-", "").ToLowerInvariant();
                Assert.Equal("52aece7e567701f23eea2fa7a6e2b327681a52db6ed1f703748039eae8fa0fbe", hash);
            }
        }
    }
}
