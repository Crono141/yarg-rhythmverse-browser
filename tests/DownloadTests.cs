using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using YargSongBrowser.Downloads;
using YargSongBrowser.Sources;
using YargSongBrowser.Sources.Rhythmverse;

namespace YargSongBrowser.Tests
{
    public class DownloadTests
    {
        internal static string NewFolder()
        {
            string path = Path.Combine(Path.GetTempPath(), "rv-dl-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        internal static SongFile Song(string id = "abc123", string artist = "Iron Maiden", string title = "Aces High", string charter = "someone") =>
            new SongFile { Source = "test", FileId = id, Artist = artist, Title = title, Charter = charter, GameFormat = "ch",
                           GameFileHash = "hash-" + id, FileUpdated = "2026-01-01 00:00:00", SongId = 42 };

        /// <summary>A zip with every file inside one wrapper folder, as many charts come.</summary>
        internal static byte[] ZipBytes(string wrapper = "Wrapped", params (string Name, string Text)[] files)
        {
            if (files.Length == 0) files = new[] { ("song.ini", "[song]\nname = Aces High\n"), ("notes.chart", "[Song]\n{\n}\n") };
            using var memory = new MemoryStream();
            using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var (name, text) in files)
                {
                    var entry = zip.CreateEntry(wrapper.Length > 0 ? wrapper + "/" + name : name);
                    using var writer = new StreamWriter(entry.Open());
                    writer.Write(text);
                }
            }
            return memory.ToArray();
        }

        private static string WriteTemp(byte[] bytes)
        {
            string path = Path.Combine(NewFolder(), "payload.download");
            File.WriteAllBytes(path, bytes);
            return path;
        }

        // ------------------------------------------------------------ detection and names

        [Theory]
        [InlineData("CON \x01\x02", PayloadKind.Con)]
        [InlineData("LIVE\x00\x00", PayloadKind.Con)]
        [InlineData("PIRS\x00\x00", PayloadKind.Con)]
        [InlineData("SNGPKG\x01\x00", PayloadKind.Sng)]
        [InlineData("Rar!\x1A\x07\x00", PayloadKind.Rar)]
        [InlineData("  <!DOCTYPE html>", PayloadKind.Html)]
        [InlineData("hello world", PayloadKind.Unknown)]
        public void Detects_payloads_by_their_first_bytes(string head, PayloadKind expected)
        {
            Assert.Equal(expected, Payload.Detect(head.Select(c => (byte) c).ToArray()));
        }

        [Fact]
        public void Detects_zip_and_7z()
        {
            Assert.Equal(PayloadKind.Zip, Payload.Detect(ZipBytes().Take(16).ToArray()));
            Assert.Equal(PayloadKind.SevenZip, Payload.Detect(Path.Combine(AppContext.BaseDirectory, "fixtures", "song.synthetic.7z")));
        }

        [Fact]
        public void Folder_names_are_artist_title_and_charter_and_safe_everywhere()
        {
            Assert.Equal("Iron Maiden - Aces High [someone]", SongFolderName.For(Song()));
            Assert.Equal("AC DC - T.N.T [x y]", SongFolderName.For(Song(artist: "AC/DC", title: "T.N.T.", charter: "x:y")));
            Assert.Equal("Song abc123", SongFolderName.For(Song(artist: "", title: "", charter: "")));
            Assert.Equal("Solo [c]", SongFolderName.For(Song(artist: "Solo", title: "", charter: "c")));
            Assert.True(SongFolderName.For(Song(title: new string('a', 300))).Length <= 120);
            Assert.Equal("Iron Maiden - Aces High [someone] (abc123)", SongFolderName.WithId(Song()));
        }

        // ------------------------------------------------------------ installer

        [Fact]
        public void A_zip_is_unpacked_without_its_wrapper_folder_and_gets_a_record()
        {
            string root = NewFolder();
            var result = new Installer(root).Install(WriteTemp(ZipBytes()), Song());

            Assert.Equal(PayloadKind.Zip, result.Kind);
            Assert.Equal(Path.Combine(root, "Iron Maiden - Aces High [someone]"), result.Folder);
            Assert.True(File.Exists(Path.Combine(result.Folder, "song.ini")));
            Assert.True(File.Exists(Path.Combine(result.Folder, "notes.chart")));
            var record = InstallRecord.Read(result.Folder);
            Assert.Equal("abc123", record.FileId);
            Assert.Equal("hash-abc123", record.GameFileHash);
            Assert.Equal("2026-01-01 00:00:00", record.FileUpdated);
            Assert.Equal("Zip", record.Payload);
            Assert.False(Directory.Exists(Path.Combine(root, Installer.StagingFolderName)));
        }

        [Fact]
        public void A_7z_is_unpacked()
        {
            string root = NewFolder();
            var result = new Installer(root).Install(Path.Combine(AppContext.BaseDirectory, "fixtures", "song.synthetic.7z"), Song());
            Assert.Equal(PayloadKind.SevenZip, result.Kind);
            Assert.Contains("name = Seven", File.ReadAllText(Path.Combine(result.Folder, "song.ini")));
        }

        [Fact]
        public void A_con_is_stored_as_it_is_under_its_rhythmverse_name()
        {
            string root = NewFolder();
            var song = Song();
            song.DownloadUrl = "https://rhythmverse.co/download_file/user/abc123/BloodBrothers_rb3con";
            var bytes = Encoding.ASCII.GetBytes("CON " + new string('x', 100));
            var result = new Installer(root).Install(WriteTemp(bytes), song);
            Assert.Equal(PayloadKind.Con, result.Kind);
            Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(result.Folder, "BloodBrothers_rb3con")));
        }

        [Fact]
        public void A_sng_gets_its_extension()
        {
            string root = NewFolder();
            var song = Song();
            song.FileName = "aces";
            var result = new Installer(root).Install(WriteTemp(Encoding.ASCII.GetBytes("SNGPKG\x01\x00\x00\x00")), song);
            Assert.True(File.Exists(Path.Combine(result.Folder, "aces.sng")));
        }

        [Fact]
        public void Web_pages_and_unknown_files_are_refused_and_nothing_is_left_behind()
        {
            string root = NewFolder();
            var installer = new Installer(root);
            Assert.Throws<InstallException>(() => installer.Install(WriteTemp(Encoding.ASCII.GetBytes("<html>nope</html>")), Song()));
            Assert.Throws<InstallException>(() => installer.Install(WriteTemp(Encoding.ASCII.GetBytes("just some bytes")), Song()));
            Assert.Empty(Directory.GetFileSystemEntries(root));
        }

        [Fact]
        public void An_archive_entry_escaping_the_folder_is_refused()
        {
            string root = NewFolder();
            var evil = ZipBytes("", ("../../escaped.txt", "x"), ("song.ini", "y"));
            Assert.Throws<InstallException>(() => new Installer(root).Install(WriteTemp(evil), Song()));
            Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(root), "escaped.txt")));
            Assert.Empty(Directory.GetFileSystemEntries(root));
        }

        [Fact]
        public void Mac_and_windows_junk_files_are_skipped()
        {
            string root = NewFolder();
            var zip = ZipBytes("", ("song.ini", "a"), ("__MACOSX/._song.ini", "junk"), (".DS_Store", "junk"), ("Thumbs.db", "junk"));
            var result = new Installer(root).Install(WriteTemp(zip), Song());
            Assert.Equal(new[] { "song-browser.json", "song.ini" },
                Directory.GetFileSystemEntries(result.Folder).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal));
        }

        [Fact]
        public void Reinstalling_replaces_the_old_copy_and_another_file_with_the_same_name_gets_its_own_folder()
        {
            string root = NewFolder();
            var installer = new Installer(root);
            var first = installer.Install(WriteTemp(ZipBytes("", ("old.txt", "1"))), Song());
            var again = installer.Install(WriteTemp(ZipBytes("", ("new.txt", "2"))), Song());
            Assert.Equal(first.Folder, again.Folder);
            Assert.False(File.Exists(Path.Combine(again.Folder, "old.txt")));
            Assert.True(File.Exists(Path.Combine(again.Folder, "new.txt")));

            var other = installer.Install(WriteTemp(ZipBytes()), Song(id: "zzz999"));
            Assert.NotEqual(first.Folder, other.Folder);
            Assert.EndsWith("(zzz999)", other.Folder);
        }

        [Fact]
        public void The_index_finds_installed_songs_by_file_id_or_file_hash()
        {
            string root = NewFolder();
            new Installer(root).Install(WriteTemp(ZipBytes()), Song());
            var index = new InstalledIndex(root);
            Assert.Equal(1, index.Count);
            Assert.True(index.IsInstalled(Song()));
            var relisted = Song(id: "other-id");
            relisted.GameFileHash = "HASH-ABC123"; // same file, listed again under another id
            Assert.True(index.IsInstalled(relisted));
            Assert.False(index.IsInstalled(Song(id: "new")));

            var newer = Song();
            newer.FileUpdated = "2026-06-01 00:00:00";
            Assert.True(index.Find(Song()).IsOutdated(newer));
            Assert.False(index.Find(Song()).IsOutdated(Song()));
        }

        // ------------------------------------------------------------ queue

        private sealed class FakeDownloader : IDownloader
        {
            public byte[] Payload = ZipBytes();
            public TimeSpan Delay = TimeSpan.FromMilliseconds(30);
            public int FailuresLeft;
            public int Calls, InFlight, MaxInFlight;
            public readonly object Lock = new object();

            public async Task DownloadAsync(SongFile song, string destination, IProgress<(long Bytes, long? Total)> progress, CancellationToken cancel)
            {
                lock (Lock) { Calls++; InFlight++; MaxInFlight = Math.Max(MaxInFlight, InFlight); }
                try
                {
                    await Task.Delay(Delay, cancel);
                    lock (Lock)
                        if (FailuresLeft > 0) { FailuresLeft--; throw new IOException("connection reset"); }
                    progress.Report((Payload.Length / 2, Payload.Length));
                    File.WriteAllBytes(destination, Payload);
                    progress.Report((Payload.Length, Payload.Length));
                }
                finally { lock (Lock) InFlight--; }
            }
        }

        private static (DownloadQueue Queue, FakeDownloader Downloader, string Root) NewQueue()
        {
            string root = NewFolder();
            var downloader = new FakeDownloader();
            var queue = new DownloadQueue(downloader, new Installer(root), new InstalledIndex(root), WorkFolder(root));
            return (queue, downloader, root);
        }

        /// <summary>Outside the songs folder, as the plugin does it.</summary>
        private static string WorkFolder(string root) => root + "-work";

        [Fact]
        public async Task The_download_is_gone_before_installed_is_reported()
        {
            var (queue, _, root) = NewQueue();
            bool leftoverAtInstalled = true;
            queue.Changed += item =>
            {
                if (item.State == DownloadState.Installed)
                    leftoverAtInstalled = Directory.Exists(WorkFolder(root)) && Directory.GetFiles(WorkFolder(root)).Length > 0;
            };
            var song = queue.Enqueue(Song());
            await WaitFor(song);
            Assert.False(leftoverAtInstalled);
        }

        [Fact]
        public void Leftovers_from_a_crash_are_removed_when_the_queue_starts()
        {
            string root = NewFolder();
            Directory.CreateDirectory(WorkFolder(root));
            File.WriteAllText(Path.Combine(WorkFolder(root), "abc.download"), "x");
            File.WriteAllText(Path.Combine(WorkFolder(root), "abc.download.part"), "x");
            Directory.CreateDirectory(Path.Combine(root, Installer.StagingFolderName, "half-built"));
            using var queue = new DownloadQueue(new FakeDownloader(), new Installer(root), new InstalledIndex(root), WorkFolder(root));
            Assert.Empty(Directory.GetFiles(WorkFolder(root)));
            Assert.False(Directory.Exists(Path.Combine(root, Installer.StagingFolderName)));
        }

        private static async Task WaitFor(DownloadItem item, int seconds = 20)
        {
            var until = DateTime.UtcNow.AddSeconds(seconds);
            // The queue's part ends at Installed; the game then finds the video and scans it (DownloadQueue.Advance).
            bool Done() => item.IsFinished || item.State == DownloadState.Installed;
            while (!Done() && DateTime.UtcNow < until) await Task.Delay(10);
            Assert.True(Done(), $"still {item.State}");
        }

        [Fact]
        public async Task Downloads_and_installs_two_at_a_time()
        {
            var (queue, downloader, root) = NewQueue();
            var items = Enumerable.Range(1, 5).Select(i => queue.Enqueue(Song(id: "id" + i, title: "Song " + i))).ToList();
            foreach (var item in items) await WaitFor(item);
            Assert.All(items, i => Assert.Equal(DownloadState.Installed, i.State));
            Assert.Equal(2, downloader.MaxInFlight);
            Assert.Equal(5, Directory.GetDirectories(root).Count(d => !Path.GetFileName(d).StartsWith(".")));
            Assert.All(items, i => Assert.Equal(1.0, i.Progress));
        }

        [Fact]
        public async Task An_installed_song_is_not_downloaded_again_and_the_same_song_is_not_queued_twice()
        {
            var (queue, downloader, _) = NewQueue();
            var first = queue.Enqueue(Song());
            Assert.Same(first, queue.Enqueue(Song()));
            await WaitFor(first);
            Assert.Same(first, queue.Enqueue(Song())); // still being processed (video, scan): not queued again
            queue.Advance(first, DownloadState.InLibrary);
            var again = queue.Enqueue(Song());
            await WaitFor(again);
            Assert.Equal(DownloadState.AlreadyInstalled, again.State);
            Assert.Equal(first.Folder, again.Folder);
            Assert.Equal(1, downloader.Calls);
        }

        [Fact]
        public async Task Download_Again_downloads_an_installed_song_and_installs_it_over_its_copy()
        {
            var (queue, downloader, _) = NewQueue();
            var first = queue.Enqueue(Song());
            await WaitFor(first);
            queue.Advance(first, DownloadState.InLibrary);

            var again = queue.Enqueue(Song(), again: true);
            Assert.True(again.Again);
            await WaitFor(again);
            Assert.Equal(DownloadState.Installed, again.State);
            Assert.Equal(first.Folder, again.Folder); // the same folder, replaced
            Assert.Equal(2, downloader.Calls);
        }

        [Fact]
        public void A_record_keeps_the_download_links_so_the_song_can_be_downloaded_again()
        {
            var song = Song();
            song.DownloadUrl = "https://example.com/file.zip";
            song.NoVideoUrl = "https://example.com/file-novideo.zip";
            var back = InstallRecord.For(song, PayloadKind.Zip, DateTime.UtcNow).ToSongFile();
            Assert.Equal("https://example.com/file.zip", back.DownloadUrl);
            Assert.Equal("https://example.com/file-novideo.zip", back.NoVideoUrl);
            Assert.True(InstallRecord.CanDownload(back));

            // An older record without links: a Rhythmverse file's download page comes from its id; others can't.
            var old = new InstallRecord { Source = "rhythmverse", FileId = "abc123" }.ToSongFile();
            Assert.Equal("https://rhythmverse.co/download/abc123", old.DownloadPageUrl);
            Assert.True(InstallRecord.CanDownload(old));
            Assert.False(InstallRecord.CanDownload(new InstallRecord { Source = "encore", FileId = "x" }.ToSongFile()));
        }

        [Fact]
        public async Task An_externally_hosted_song_is_flagged_not_downloaded()
        {
            var (queue, downloader, _) = NewQueue();
            var song = Song();
            song.ExternalUrl = "https://drive.google.com/x";
            var item = queue.Enqueue(song);
            await WaitFor(item);
            Assert.Equal(DownloadState.External, item.State);
            Assert.Equal("https://drive.google.com/x", item.ExternalUrl);
            Assert.Equal(0, downloader.Calls);
        }

        [Fact]
        public async Task Network_failures_are_retried_then_reported()
        {
            var (queue, downloader, _) = NewQueue();
            downloader.FailuresLeft = 2;
            var item = queue.Enqueue(Song());
            await WaitFor(item, 30);
            Assert.Equal(DownloadState.Installed, item.State);
            Assert.Equal(3, item.Attempts);

            downloader.FailuresLeft = 10;
            var failing = queue.Enqueue(Song(id: "bad"));
            await WaitFor(failing, 30);
            Assert.Equal(DownloadState.Failed, failing.State);
            Assert.Contains("connection reset", failing.Error);

            downloader.FailuresLeft = 0;
            queue.Retry(failing);
            await WaitFor(failing);
            Assert.Equal(DownloadState.Installed, failing.State);
        }

        [Fact]
        public async Task A_bad_payload_fails_with_a_reason()
        {
            var (queue, downloader, _) = NewQueue();
            downloader.Payload = Encoding.ASCII.GetBytes("<html>error</html>");
            var item = queue.Enqueue(Song());
            await WaitFor(item);
            Assert.Equal(DownloadState.Failed, item.State);
            Assert.Contains("web page", item.Error);
        }

        [Fact]
        public async Task Cancelling_stops_a_download_and_leaves_nothing()
        {
            var (queue, downloader, root) = NewQueue();
            downloader.Delay = TimeSpan.FromSeconds(10);
            var item = queue.Enqueue(Song());
            await Task.Delay(100);
            queue.Cancel(item);
            await WaitFor(item);
            Assert.Equal(DownloadState.Cancelled, item.State);
            Assert.DoesNotContain(Directory.GetDirectories(root), d => !Path.GetFileName(d).StartsWith("."));
        }
    }
}
