using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;
using YargSongBrowser.Downloads;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Tests
{
    public class DownloadsListTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "sb-list-" + Guid.NewGuid().ToString("N"));

        public DownloadsListTests() => Directory.CreateDirectory(_root);

        public void Dispose()
        {
            try { Directory.Delete(_root, true); } catch { /* best effort */ }
        }

        private static SongFile Song(string id, string title = null) =>
            new SongFile { Source = "rhythmverse", FileId = id, Title = title ?? id, Artist = "Artist " + id, Album = "Album " + id };

        // DownloadItem's constructor and setters are the queue's; tests set the state the way the queue would.
        private static DownloadItem Item(SongFile song, DownloadState state, string error = null, DateTime? finished = null)
        {
            var item = (DownloadItem) Activator.CreateInstance(typeof(DownloadItem), BindingFlags.NonPublic | BindingFlags.Instance, null, new object[] { song }, null);
            typeof(DownloadItem).GetProperty(nameof(DownloadItem.State)).SetValue(item, state);
            typeof(DownloadItem).GetProperty(nameof(DownloadItem.Error)).SetValue(item, error);
            typeof(DownloadItem).GetProperty(nameof(DownloadItem.FinishedAt)).SetValue(item, finished);
            return item;
        }

        private InstalledSong Installed(SongFile song, DateTime at, string payload = "Zip")
        {
            string folder = Path.Combine(_root, song.FileId);
            Directory.CreateDirectory(folder);
            var record = InstallRecord.For(song, Enum.Parse<PayloadKind>(payload), at);
            return new InstalledSong { Folder = folder, Record = record };
        }

        [Fact]
        public void Rows_are_in_progress_then_failed_then_downloaded_newest_first()
        {
            var t0 = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);
            var queued = Item(Song("q"), DownloadState.Queued);
            var video = Item(Song("v"), DownloadState.FindingVideo);
            var failedNow = Item(Song("f"), DownloadState.Failed, "404", t0.AddHours(2));
            var savedOld = new FailedDownload { Song = Song("old"), Error = "timeout", At = t0 };
            var savedSinceDownloaded = new FailedDownload { Song = Song("d1"), Error = "x", At = t0 };
            var installed = new[] { Installed(Song("d1"), t0.AddHours(1)), Installed(Song("d2"), t0.AddHours(3)) };

            var rows = DownloadsList.Build(new[] { queued, video, failedNow }, installed, new[] { savedOld, savedSinceDownloaded });

            Assert.Equal(new[] { "q", "v", "f", "old", "d2", "d1" }, rows.Select(r => r.Song.FileId));
            Assert.Equal(new[] { DownloadsSection.InProgress, DownloadsSection.InProgress, DownloadsSection.Failed, DownloadsSection.Failed,
                DownloadsSection.Downloaded, DownloadsSection.Downloaded }, rows.Select(r => r.Section));
            Assert.Equal("Album d2", rows[4].Song.Album); // from its record
        }

        [Fact]
        public void A_song_being_downloaded_again_shows_only_in_progress()
        {
            var t0 = DateTime.UtcNow;
            var again = Item(Song("u"), DownloadState.Downloading);
            var rows = DownloadsList.Build(new[] { again }, new[] { Installed(Song("u"), t0) }, Array.Empty<FailedDownload>());
            Assert.Equal(DownloadsSection.InProgress, Assert.Single(rows).Section);
        }

        [Theory]
        [InlineData(DownloadState.Queued, false, "Queued")]
        [InlineData(DownloadState.Installing, false, "Processing")]
        [InlineData(DownloadState.FindingVideo, false, "Finding Video")]
        [InlineData(DownloadState.Scanning, false, "Processing")]
        [InlineData(DownloadState.InLibrary, false, "In Library")]
        [InlineData(DownloadState.InLibrary, true, "Can't Play")]
        [InlineData(DownloadState.Failed, false, "Failed")]
        [InlineData(DownloadState.Cancelled, false, "Cancelled")]
        public void Statuses_are_named_for_the_player(DownloadState state, bool cantPlay, string status)
        {
            var entry = new DownloadEntry { Song = Song("s"), Item = Item(Song("s"), state) };
            Assert.Equal(status, DownloadsList.Status(entry, cantPlay));
        }

        [Fact]
        public void A_song_has_a_video_by_its_files_or_its_record()
        {
            var song = Installed(Song("vid"), DateTime.UtcNow);
            var entry = new DownloadEntry { Song = song.Record.ToSongFile(), Installed = song };
            Assert.False(DownloadsList.HasVideo(entry));
            File.WriteAllText(Path.Combine(song.Folder, "bloodbrothers.webm"), ""); // beside a CON
            Assert.True(DownloadsList.HasVideo(entry));

            var sng = Installed(Song("sng"), DateTime.UtcNow, "Sng");
            sng.Record.BundledVideo = true;
            Assert.True(DownloadsList.HasVideo(new DownloadEntry { Song = sng.Record.ToSongFile(), Installed = sng }));
        }

        [Fact]
        public void Failures_are_saved_and_forgotten_once_downloaded()
        {
            string path = Path.Combine(_root, "history.json");
            var history = new DownloadHistory(path);
            history.Record(Item(Song("a"), DownloadState.Failed, "404 Not Found", DateTime.UtcNow));
            history.Record(Item(Song("b"), DownloadState.Cancelled, null, DateTime.UtcNow));
            history.Record(Item(Song("c"), DownloadState.Downloading));

            var reloaded = new DownloadHistory(path);
            Assert.Equal(new[] { "a", "b" }, reloaded.Failed.Select(f => f.Song.FileId).OrderBy(x => x));
            Assert.Equal("404 Not Found", reloaded.Failed.Single(f => f.Song.FileId == "a").Error);
            Assert.Equal("Artist a", reloaded.Failed.Single(f => f.Song.FileId == "a").Song.Artist); // enough to retry

            reloaded.Record(Item(Song("a"), DownloadState.InLibrary));
            Assert.Equal(new[] { "b" }, new DownloadHistory(path).Failed.Select(f => f.Song.FileId));
        }

        [Fact]
        public void An_old_record_still_gives_a_song_and_date()
        {
            var record = new InstallRecord { Source = "encore", FileId = "x", Title = "T", Artist = "A", Payload = "Con", DownloadedAt = "2026-12-19T20:00:00Z" };
            var song = record.ToSongFile();
            Assert.Equal(("encore:x", "T", "A", "", true), (song.Key, song.Title, song.Artist, song.Album, song.IsCon));
            Assert.Equal(new DateTime(2026, 12, 19, 20, 0, 0, DateTimeKind.Utc), record.DownloadedAtUtc);
        }
    }
}
