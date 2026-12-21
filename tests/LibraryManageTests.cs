using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using YargSongBrowser.Downloads;
using YargSongBrowser.Manage;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Tests
{
    public class LibraryManageTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "sb-manage-" + Guid.NewGuid().ToString("N"));
        private static readonly DateTime Now = new DateTime(2026, 12, 21, 18, 0, 0, DateTimeKind.Utc);

        public LibraryManageTests() => Directory.CreateDirectory(_root);

        public void Dispose()
        {
            try { Directory.Delete(_root, true); } catch { /* best effort */ }
        }

        private string Chart(string name, bool video = false, string parent = null)
        {
            string folder = Path.Combine(parent ?? Path.Combine(_root, "Songs"), name);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "song.ini"), "[song]\nname = " + name + "\n");
            File.WriteAllText(Path.Combine(folder, "notes.chart"), "x");
            if (video) File.WriteAllText(Path.Combine(folder, "video.webm"), "v");
            return folder;
        }

        private static LibrarySong FolderSong(string folder, string artist, string title, string hash = null, string charter = "") => new LibrarySong
        {
            Hash = hash ?? Guid.NewGuid().ToString("N"),
            Artist = artist,
            Title = title,
            Charter = charter,
            Location = folder,
            Kind = SongKind.Folder,
        };

        private string Con(string name, string parent = null)
        {
            string folder = parent ?? Path.Combine(_root, "Songs", "Rock Band");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, name);
            File.WriteAllText(path, "CON ...");
            return path;
        }

        private static LibrarySong ConSong(string con, string sub, string title) => new LibrarySong
        {
            Hash = Guid.NewGuid().ToString("N"), Artist = "Band", Title = title, Location = con, Kind = SongKind.Con, SubName = sub,
        };

        // ------------------------------------------------------------ choices

        [Fact]
        public void HiddenSongsAndVideoChoicesAreKeptBetweenSessions()
        {
            string path = Path.Combine(_root, "config", "library.json");
            var choices = new LibraryChoices(path);
            var song = FolderSong("/songs/a", "Artist", "Song", "ABCD");
            choices.Hide(song, Now);
            choices.Hide(song, Now); // once only
            choices.SetUsedVideo(song.Key, "https://www.youtube.com/watch?v=AAAAAAAAAAA");
            Assert.True(choices.RejectUsedVideo(song.Key));
            choices.SetUsedVideo(song.Key, "https://www.youtube.com/watch?v=BBBBBBBBBBB");

            var again = new LibraryChoices(path);
            Assert.True(again.IsHidden("abcd"));
            Assert.Single(again.Hidden);
            Assert.Equal(SongKind.Folder, again.Hidden[0].Kind);
            var video = again.VideoFor(song.Key);
            Assert.Equal("https://www.youtube.com/watch?v=BBBBBBBBBBB", video.Used);
            Assert.Equal(new[] { "https://www.youtube.com/watch?v=AAAAAAAAAAA" }, video.Rejected);

            again.Unhide("ABCD");
            Assert.False(new LibraryChoices(path).IsHidden("ABCD"));
        }

        [Fact]
        public void RejectingAnUnknownVideoSaysSo()
        {
            var choices = new LibraryChoices(null);
            Assert.False(choices.RejectUsedVideo("/songs/a"));
        }

        [Fact]
        public void ABrokenChoicesFileStartsEmptyAndIsKept()
        {
            string path = Path.Combine(_root, "library.json");
            File.WriteAllText(path, "{ not json");
            var choices = new LibraryChoices(path);
            Assert.Empty(choices.Hidden);
            Assert.True(File.Exists(path + ".broken"));
        }

        [Fact]
        public void MovingTheDownloadFolderTakesHiddenSongsVideosAndRemovedSongsAlong()
        {
            var choices = new LibraryChoices(null);
            string from = Path.Combine(_root, "Old"), to = Path.Combine(_root, "New");
            var song = FolderSong(Path.Combine(from, "A - B"), "A", "B", "11");
            var con = ConSong(Path.Combine(from, "Pack", "pack_con"), "sub", "C");
            choices.Hide(song, Now);
            choices.SetUsedVideo(con.Key, "https://youtu.be/AAAAAAAAAAA");
            choices.AddRemoved(new RemovedSong { Id = "r", Moved = { new MovedPath { From = Path.Combine(from, "X"), To = "/removed/X" } } });

            choices.Relocate(from, to);

            Assert.Equal(Path.Combine(to, "A - B"), choices.Hidden[0].Location);
            Assert.Equal("https://youtu.be/AAAAAAAAAAA", choices.VideoFor(Path.Combine(to, "Pack", "pack_con") + "|sub").Used);
            Assert.Equal(Path.Combine(to, "X"), choices.Removed[0].OriginalPath);
            Assert.Equal("/elsewhere/song", LibraryChoices.Moved("/elsewhere/song", from, to));
        }

        [Fact]
        public void PlacesMovedAwayAreForgottenOnceYargHasRescanned()
        {
            var choices = new LibraryChoices(null);
            choices.AddMovedAway("/old/a", Now.AddHours(-2));
            choices.AddMovedAway("/old/b", Now);
            choices.ForgetMovedAwayBefore(Now.AddHours(-1));
            Assert.Equal(new[] { "/old/b" }, choices.MovedAwayPlaces());
        }

        // ------------------------------------------------------------ removing

        [Fact]
        public void TheRemovedSongsFolderIsNeverOneYargScans()
        {
            string downloads = Path.Combine(_root, "YARG Songs", "Downloads");
            string home = Path.Combine(_root, "home");
            Assert.Equal(Path.Combine(_root, "YARG Songs", "Removed Songs"),
                LibraryFiles.RemovedFolder("", downloads, home, new[] { downloads }));
            // The parent is a song folder too: the home folder is used.
            Assert.Equal(Path.Combine(home, "YARG Removed Songs"),
                LibraryFiles.RemovedFolder(null, downloads, home, new[] { Path.Combine(_root, "YARG Songs") }));
            Assert.Null(LibraryFiles.RemovedFolder(Path.Combine(_root, "YARG Songs", "Gone"), downloads, home, new[] { Path.Combine(_root, "YARG Songs") }));
            Assert.Equal("/custom", LibraryFiles.RemovedFolder(" /custom ", downloads, home, new[] { downloads }));
        }

        [Fact]
        public void ARemovedChartGoesToTheRemovedFolderAndComesBack()
        {
            string folder = Chart("Artist - Song");
            var song = FolderSong(folder, "Artist", "Song");
            string removedFolder = Path.Combine(_root, "Removed");
            var time = File.GetLastWriteTimeUtc(Path.Combine(folder, "song.ini"));

            var removed = LibraryFiles.Remove(song, new[] { song }, removedFolder, Now);
            Assert.False(Directory.Exists(folder));
            Assert.Equal(Path.Combine(removedFolder, "Artist - Song"), removed.StoredPath);
            Assert.Equal(folder, removed.OriginalPath);
            Assert.True(File.Exists(Path.Combine(removed.StoredPath, "song.ini")));

            LibraryFiles.Restore(removed);
            Assert.True(File.Exists(Path.Combine(folder, "song.ini")));
            Assert.Equal(time, File.GetLastWriteTimeUtc(Path.Combine(folder, "song.ini")));
            Assert.False(Directory.Exists(removed.StoredPath));
        }

        [Fact]
        public void RemovingTwoSongsOfTheSameNameKeepsBoth()
        {
            string removedFolder = Path.Combine(_root, "Removed");
            var a = FolderSong(Chart("Same", parent: Path.Combine(_root, "One")), "A", "Same");
            var b = FolderSong(Chart("Same", parent: Path.Combine(_root, "Two")), "A", "Same");
            var first = LibraryFiles.Remove(a, new[] { a }, removedFolder, Now);
            var second = LibraryFiles.Remove(b, new[] { b }, removedFolder, Now);
            Assert.Equal(Path.Combine(removedFolder, "Same"), first.StoredPath);
            Assert.Equal(Path.Combine(removedFolder, "Same (2)"), second.StoredPath);
        }

        [Fact]
        public void RestoringWontOverwriteWhatIsThereNow()
        {
            string folder = Chart("Artist - Song");
            var song = FolderSong(folder, "Artist", "Song");
            var removed = LibraryFiles.Remove(song, new[] { song }, Path.Combine(_root, "Removed"), Now);
            Chart("Artist - Song"); // downloaded again meanwhile
            var e = Assert.Throws<IOException>(() => LibraryFiles.Restore(removed));
            Assert.Contains("something else is at", e.Message);
            Assert.True(Directory.Exists(removed.StoredPath));
        }

        [Fact]
        public void RemovingACONTakesItsSongsVideosAlongAndLeavesTheOthers()
        {
            string con = Con("pack_con");
            string other = Con("other_con");
            string folder = Path.GetDirectoryName(con);
            File.WriteAllText(Path.Combine(folder, "song1.webm"), "v");
            File.WriteAllText(Path.Combine(folder, "othersong.webm"), "v");
            var one = ConSong(con, "song1", "One");
            var two = ConSong(con, "song2", "Two");
            var elsewhere = ConSong(other, "othersong", "Other");

            var removed = LibraryFiles.Remove(two, new[] { one, two, elsewhere }, Path.Combine(_root, "Removed"), Now);
            Assert.False(File.Exists(con));
            Assert.False(File.Exists(Path.Combine(folder, "song1.webm")));
            Assert.True(File.Exists(other));
            Assert.True(File.Exists(Path.Combine(folder, "othersong.webm")));
            Assert.Equal("pack_con (2 songs)", removed.Title);
            Assert.Equal(new[] { "Band - One", "Band - Two" }, removed.Songs);
            Assert.Equal(2, removed.Moved.Count);
            Assert.Equal(Path.Combine(_root, "Removed", "pack_con", "pack_con"), removed.StoredPath);

            LibraryFiles.Restore(removed);
            Assert.True(File.Exists(con));
            Assert.True(File.Exists(Path.Combine(folder, "song1.webm")));
            Assert.False(Directory.Exists(Path.Combine(_root, "Removed", "pack_con")));
        }

        [Fact]
        public void DeletingForGoodRemovesTheFiles()
        {
            var song = FolderSong(Chart("Gone"), "A", "Gone");
            var removed = LibraryFiles.Remove(song, new[] { song }, Path.Combine(_root, "Removed"), Now);
            LibraryFiles.DeleteForGood(removed);
            Assert.False(Directory.Exists(removed.StoredPath));
        }

        [Fact]
        public void RemovingASongWhoseFilesAreGoneFails()
        {
            var song = FolderSong(Path.Combine(_root, "nothing"), "A", "B");
            Assert.Throws<IOException>(() => LibraryFiles.Remove(song, new[] { song }, Path.Combine(_root, "Removed"), Now));
        }

        // ------------------------------------------------------------ videos

        [Fact]
        public void DeletingAChartsVideoPutsBackTheSongIniChvideoChanged()
        {
            string folder = Chart("Song", video: true);
            File.Copy(Path.Combine(folder, "song.ini"), Path.Combine(folder, LibraryFiles.ChvideoIniBackup));
            File.AppendAllText(Path.Combine(folder, "song.ini"), "video_start_time = 120\n");
            var song = FolderSong(folder, "A", "Song");
            Assert.True(song.HasVideo());

            var result = LibraryFiles.DeleteVideo(song);
            Assert.Null(result.Error);
            Assert.Equal(1, result.Deleted);
            Assert.True(result.IniRestored);
            Assert.False(File.Exists(Path.Combine(folder, "video.webm")));
            Assert.DoesNotContain("video_start_time", File.ReadAllText(Path.Combine(folder, "song.ini")));
            Assert.False(File.Exists(Path.Combine(folder, LibraryFiles.ChvideoIniBackup)));
            Assert.False(song.HasVideo());
        }

        [Fact]
        public void DeletingACONSongsVideoLeavesItsNeighbours()
        {
            string con = Con("pack_con");
            string folder = Path.GetDirectoryName(con);
            File.WriteAllText(Path.Combine(folder, "song1.webm"), "v");
            File.WriteAllText(Path.Combine(folder, "song2.mp4"), "v");
            var result = LibraryFiles.DeleteVideo(ConSong(con, "song1", "One"));
            Assert.Equal(1, result.Deleted);
            Assert.True(File.Exists(Path.Combine(folder, "song2.mp4")));
        }

        [Fact]
        public void AVideoSharedByACONsSongsOrInsideASngIsntDeleted()
        {
            string con = Con("pack_con");
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(con), "pack_con.webm"), "v");
            Assert.Equal("its video is shared with the other songs beside it", LibraryFiles.DeleteVideo(ConSong(con, "song1", "One")).Error);
            var sng = new LibrarySong { Location = Path.Combine(_root, "x.sng"), Kind = SongKind.Sng };
            Assert.Equal("its video is inside the .sng file", LibraryFiles.DeleteVideo(sng).Error);
            Assert.Null(sng.HasVideo());
        }

        // ------------------------------------------------------------ moving downloads

        [Fact]
        public void MovingDownloadsTakesOnlyDownloadsAndSkipsNamesAlreadyThere()
        {
            string from = Path.Combine(_root, "Old"), to = Path.Combine(_root, "New");
            foreach (string name in new[] { "A", "B", "C" })
            {
                string folder = Chart(name, parent: from);
                File.WriteAllText(Path.Combine(folder, InstallRecord.FileName), "{}");
            }
            Chart("Not a download", parent: from);
            Chart("C", parent: to);
            var seen = new List<int>();

            var result = LibraryFiles.MoveDownloads(from, to, (done, total) => seen.Add(done));

            Assert.Equal(2, result.Moved);
            Assert.Equal(new[] { "C" }, result.Skipped);
            Assert.Empty(result.Failed);
            Assert.True(result.OldFolderHasSongs);
            Assert.True(File.Exists(Path.Combine(to, "A", InstallRecord.FileName)));
            Assert.Equal(new[] { 1, 2, 3 }, seen);
        }

        [Fact]
        public void AnEmptiedOldFolderCanBeDroppedFromYargsFolders()
        {
            string from = Path.Combine(_root, "Old"), to = Path.Combine(_root, "New");
            File.WriteAllText(Path.Combine(Chart("A", parent: from), InstallRecord.FileName), "{}");
            File.WriteAllText(Path.Combine(from, ".hidden"), "");
            Assert.False(LibraryFiles.MoveDownloads(from, to).OldFolderHasSongs);
        }

        [Fact]
        public void UniqueNamesKeepDotsInNamesThatArentExtensions()
        {
            Directory.CreateDirectory(Path.Combine(_root, "Mr. Brightside"));
            File.WriteAllText(Path.Combine(_root, "song.sng"), "");
            Assert.Equal(Path.Combine(_root, "Mr. Brightside (2)"), LibraryFiles.UniquePath(Path.Combine(_root, "Mr. Brightside")));
            Assert.Equal(Path.Combine(_root, "song (2).sng"), LibraryFiles.UniquePath(Path.Combine(_root, "song.sng")));
        }

        // ------------------------------------------------------------ the lists

        private static DownloadEntry Downloaded(string folder, string title, DateTime at) => new DownloadEntry
        {
            Section = DownloadsSection.Downloaded,
            Song = new SongFile { Source = "rhythmverse", FileId = title, Title = title, Artist = "Band" },
            Installed = new InstalledSong { Folder = folder, Record = new InstallRecord() },
            At = at,
        };

        [Fact]
        public void AllSongsAreListedByArtistUnderTheirLetter()
        {
            var input = new LibraryInput
            {
                Songs = new[]
                {
                    FolderSong("/s/1", "The Zombies", "Time of the Season"),
                    FolderSong("/s/2", "Anthrax", "Madhouse"),
                    FolderSong("/s/3", "3 Doors Down", "Kryptonite"),
                    FolderSong("/s/4", "Ánimo", "Uno"),
                },
                HasVideo = _ => false,
            };
            var rows = LibraryViews.Build(LibraryView.AllSongs, input);
            Assert.Equal(new[] { "3 Doors Down", "Ánimo", "Anthrax", "The Zombies" }, rows.Select(r => r.Artist));
            Assert.Equal(new[] { "#", "A", "A", "Z" }, rows.Select(r => r.Section));
            Assert.Equal("The Zombies", rows.Last().Artist);
        }

        [Fact]
        public void NoVideoListsOnlySongsThatCouldGetOne()
        {
            var with = FolderSong("/s/1", "A", "With");
            var without = FolderSong("/s/2", "A", "Without");
            var sng = new LibrarySong { Hash = "3", Artist = "A", Title = "Sng", Location = "/s/3.sng", Kind = SongKind.Sng };
            var input = new LibraryInput { Songs = new[] { with, without, sng }, HasVideo = s => s == with };
            var rows = LibraryViews.Build(LibraryView.NoVideo, input);
            Assert.Equal(new[] { "Without" }, rows.Select(r => r.Title));
        }

        [Fact]
        public void DuplicatesAreGroupedUnderOneHeaderEach()
        {
            var input = new LibraryInput
            {
                Songs = new[]
                {
                    FolderSong("/s/1", "Iron Maiden", "The Trooper", charter: "Harmonix"),
                    FolderSong("/s/2", "Iron Maiden", "The Trooper!", charter: "Someone"),
                    FolderSong("/s/3", "Iron Maiden", "The Trooper (Live)"),
                    FolderSong("/s/4", "Anthrax", "Madhouse"),
                },
                HasVideo = _ => null,
            };
            var rows = LibraryViews.Build(LibraryView.Duplicates, input);
            Assert.Equal(2, rows.Count);
            Assert.All(rows, r => Assert.Equal("Iron Maiden - The Trooper  ·  2 copies", r.Section));
            Assert.Equal(new[] { "Harmonix", "Someone" }, rows.Select(r => r.Song.Charter));
        }

        [Fact]
        public void DownloadedListsEachSongOfAPackAndDownloadsYargHasNoSongFrom()
        {
            string pack = Path.Combine(_root, "Downloads", "Pack");
            string broken = Path.Combine(_root, "Downloads", "Broken");
            string hiddenFolder = Path.Combine(_root, "Downloads", "Hidden");
            var one = ConSong(Path.Combine(pack, "pack_con"), "a", "One");
            var two = ConSong(Path.Combine(pack, "pack_con"), "b", "Two");
            var hidden = FolderSong(hiddenFolder, "Band", "Secret", "HH");
            var input = new LibraryInput
            {
                Songs = new[] { two, one, FolderSong("/elsewhere", "X", "Y") },
                Downloads = new[]
                {
                    Downloaded(pack, "Pack", Now),
                    Downloaded(broken, "Broken", Now.AddMonths(-1)),
                    Downloaded(hiddenFolder, "Secret", Now.AddMonths(-1)),
                },
                Hidden = new[] { new HiddenSong { Hash = "HH", Artist = "Band", Title = "Secret", Location = hiddenFolder } },
                HasVideo = _ => false,
            };
            var rows = LibraryViews.Build(LibraryView.Downloaded, input);
            Assert.Equal(new[] { "One", "Two", "Broken", "Secret" }, rows.Select(r => r.Title));
            Assert.Equal(LibraryViews.MonthOf(Now), rows[0].Section);
            Assert.NotNull(rows[0].Download);
            Assert.Null(rows[2].Song);
            Assert.NotNull(rows[3].Hidden);
            Assert.Equal(rows.Count, rows.Select(r => r.Key).Distinct().Count());
        }

        [Fact]
        public void BuildingEveryListLooksEachVideoUpOnce()
        {
            var songs = Enumerable.Range(0, 5).Select(i => FolderSong("/s/" + i, "A", "Song " + i)).ToArray();
            int checks = 0;
            var all = LibraryViews.BuildAll(new LibraryInput { Songs = songs, HasVideo = _ => { checks++; return false; } });
            Assert.Equal(5, all[LibraryView.AllSongs].Count);
            Assert.Equal(5, all[LibraryView.NoVideo].Count);
            Assert.Equal(5, checks);
            Assert.Equal(LibraryViews.All.Length, all.Count);
        }

        [Fact]
        public void SearchMatchesEveryWordAnywhere()
        {
            var rows = LibraryViews.Build(LibraryView.AllSongs, new LibraryInput
            {
                Songs = new[] { FolderSong("/s/Iron Maiden - Aces High", "Iron Maiden", "Aces High"), FolderSong("/s/2", "Anthrax", "Madhouse") },
                HasVideo = _ => false,
            });
            Assert.Single(LibraryViews.Search(rows, "maiden aces"));
            Assert.Single(LibraryViews.Search(rows, "MADHOUSE"));
            Assert.Equal(2, LibraryViews.Search(rows, "  ").Count);
            Assert.Empty(LibraryViews.Search(rows, "maiden madhouse"));
        }

        [Fact]
        public void ALibrarySongBecomesARowTheSidebarCanShow()
        {
            var song = FolderSong("/s/1", "A", "B");
            song.LengthMs = 245_000;
            song.Year = 1999;
            var file = new LibraryRow { Song = song, HasVideo = true }.ToSongFile();
            Assert.Equal(245, file.SongLengthSeconds);
            Assert.Equal("library", file.Source);
            Assert.True(file.HasVideo);
        }

        // ------------------------------------------------------------ chvideo

        [Fact]
        public void SkippedVideosAreOnlyPassedToAChvideoThatKnowsTheOption()
        {
            var settings = new VideoSettings { MinHeight = 0, AllowFanUploads = false, SkipVideos = { "https://youtu.be/AAAAAAAAAAA", " " } };
            Assert.Equal(new[] { "auto", "/song", "--yes", "--skip-video", "https://youtu.be/AAAAAAAAAAA" },
                Chvideo.Arguments("/song", settings, canSkip: true));
            Assert.Equal(new[] { "auto", "/song", "--yes" }, Chvideo.Arguments("/song", settings));
        }

        [Fact]
        public void TheInstalledVideoIsReadFromChvideosSummary()
        {
            const string output = "Summary\n  OK    Band - Song  (offset +120 ms)\n        from https://www.youtube.com/watch?v=AAAAAAAAAAA\n";
            Assert.Equal("https://www.youtube.com/watch?v=AAAAAAAAAAA", Chvideo.InstalledSource(output));
            Assert.Null(Chvideo.InstalledSource("  OK    Band - Song\n"));
            Assert.True(Chvideo.HelpListsSkip("  --skip-video URL_OR_ID  Leave this video out"));
            Assert.False(Chvideo.HelpListsSkip("usage: chvideo auto [-h]"));
        }
    }
}
