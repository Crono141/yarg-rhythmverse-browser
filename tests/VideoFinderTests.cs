using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Xunit;
using YargSongBrowser.Downloads;

namespace YargSongBrowser.Tests
{
    public class VideoFinderTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "sb-video-" + Guid.NewGuid().ToString("N"));

        public VideoFinderTests() => Directory.CreateDirectory(_root);

        public void Dispose()
        {
            try { Directory.Delete(_root, true); } catch { /* best effort */ }
        }

        private string Song(string name, params string[] files)
        {
            string folder = Path.Combine(_root, name);
            Directory.CreateDirectory(folder);
            foreach (string f in files) File.WriteAllText(Path.Combine(folder, f), "");
            return folder;
        }

        [Theory]
        [InlineData("video.webm", true)]
        [InlineData("Video.MP4", true)]
        [InlineData("bg.mov", true)]
        [InlineData("background.mkv", true)]
        [InlineData("video.avi", false)]
        [InlineData("intro.webm", false)]
        [InlineData("background.png", false)]
        public void Video_files_are_the_names_and_extensions_yarg_plays(string file, bool video)
        {
            Assert.Equal(video, SongVideos.IsVideoFile(file));
        }

        [Fact]
        public void Only_unpacked_charts_without_a_video_need_one()
        {
            string plain = Song("A - Plain", "song.ini", "notes.chart");
            Song("B - Has Video", "song.ini", "notes.mid", "video.webm");
            Song("C - Sng", "C - Sng.sng");
            string nested = Path.Combine(Song("D - Pack"), "Inner Song");
            Directory.CreateDirectory(nested);
            File.WriteAllText(Path.Combine(nested, "Song.ini"), "");

            var missing = SongVideos.FoldersMissingVideo(_root);
            Assert.Equal(new[] { plain, nested }.OrderBy(p => p), missing.OrderBy(p => p));
            Assert.Empty(SongVideos.FoldersMissingVideo(Path.Combine(_root, "C - Sng")));
        }

        [Fact]
        public void Chvideo_is_found_in_the_setting_then_path_then_uvs_folder()
        {
            var present = new HashSet<string> { "/opt/tools/chvideo", "/usr/bin/chvideo", "/home/p/.local/bin/chvideo" };
            bool Exists(string p) => present.Contains(p);

            Assert.Equal("/opt/tools/chvideo", Chvideo.Find("/opt/tools/chvideo", "/usr/bin", "/home/p", false, Exists));
            Assert.Null(Chvideo.Find("/nowhere/chvideo", "/usr/bin", "/home/p", false, Exists));
            Assert.Equal("/usr/bin/chvideo", Chvideo.Find("", "/usr/local/bin:/usr/bin", "/home/p", false, Exists));
            Assert.Equal("/home/p/.local/bin/chvideo", Chvideo.Find("", "/usr/local/bin", "/home/p", false, Exists));
            Assert.Null(Chvideo.Find("", "/usr/local/bin", "/home/q", false, Exists));
        }

        [Fact]
        public void Arguments_ask_for_one_song_without_questions()
        {
            var settings = new VideoSettings { AllowFanUploads = true, MinHeight = 480 };
            Assert.Equal(new[] { "auto", "/s/A - B", "--yes", "--allow-unofficial", "--min-height", "480" },
                Chvideo.Arguments("/s/A - B", settings));

            settings = new VideoSettings { AllowFanUploads = false, MinHeight = 0 };
            Assert.Equal(new[] { "auto", "/s/A - B", "--yes" }, Chvideo.Arguments("/s/A - B", settings));
        }

        [Theory]
        [InlineData("auto", "auto")]
        [InlineData("/s/AC-DC - Back In Black", "\"/s/AC-DC - Back In Black\"")]
        [InlineData("Guns N' Roses", "\"Guns N' Roses\"")]
        [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
        [InlineData(@"C:\Songs\A B\", "\"C:\\Songs\\A B\\\\\"")]
        [InlineData("", "\"\"")]
        public void Arguments_are_quoted_for_windows_and_mono(string arg, string quoted)
        {
            Assert.Equal(quoted, Chvideo.Quote(arg));
        }

        [Fact]
        public void The_reason_comes_from_chvideos_plan_line()
        {
            string output = "Library: 1 songs, 1 without a video\n\nPlan:\n" +
                "    1. Dethklok - Murmaider  ->  FAILED: no music video found (rejected: doesn't look official (fan re-upload?) x4)\n\nNothing to do.\n";
            Assert.Equal("no music video found (rejected: doesn't look official (fan re-upload?) x4)", Chvideo.FailureReason(output));

            output = "Plan:\n    1. A - B  ->  FAILED: search failed: query \"A B\" page 1: Unable to download API page: (proxy)\n";
            Assert.Equal("search failed: query \"A B\" page 1", Chvideo.FailureReason(output));

            Assert.Equal("ERROR: ffmpeg not found", Chvideo.FailureReason("starting\nERROR: ffmpeg not found\n\n"));
            Assert.Equal("chvideo added no video", Chvideo.FailureReason(""));
        }

        [Fact]
        public void A_run_adds_the_video_chvideo_writes_and_reports_one_it_doesnt()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return; // the stand-in chvideo is a shell script

            // A stand-in chvideo: writes video.webm unless the song's name says otherwise, prints a plan line like the
            // real one, and records its arguments.
            string fake = Path.Combine(_root, "chvideo");
            File.WriteAllText(fake, "#!/bin/sh\n" +
                "printf '%s\\n' \"$@\" > \"$2/args.txt\"\n" +
                "case \"$2\" in *Nothing*) echo '    1. X  ->  FAILED: no music video found (rejected: live x3)'; exit 0;; esac\n" +
                "echo done > \"$2/video.webm\"\n");
            File.SetUnixFileMode(fake, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            string found = Song("A - Found Song", "song.ini");
            string nothing = Song("B - Nothing Song", "song.ini");
            string sng = Song("C - Packed", "C - Packed.sng");
            var finder = new VideoFinder(fake, Path.Combine(_root, "logs"), inFlatpak: false);
            var settings = new VideoSettings { AllowFanUploads = true, MinHeight = 720 };

            var tasks = new[]
            {
                finder.FindAsync(found, "A - Found Song", settings),
                finder.FindAsync(nothing, "B - Nothing Song", settings),
                finder.FindAsync(sng, "C - Packed", settings),
            };
            Assert.Same(tasks[0], finder.FindAsync(found, "A - Found Song", settings)); // asking again: the same task
            Assert.True(System.Threading.Tasks.Task.WaitAll(tasks, TimeSpan.FromSeconds(20)));
            var results = tasks.SelectMany(t => t.Result).ToList();

            Assert.Equal(3, results.Count);
            Assert.Equal(0, finder.Pending);
            Assert.False(finder.IsQueued(found));
            var a = results.Single(r => r.Folder == found);
            Assert.True(a.Added);
            Assert.Equal(new[] { "auto", found, "--yes", "--allow-unofficial", "--min-height", "720" },
                File.ReadAllLines(Path.Combine(found, "args.txt")));
            Assert.True(File.Exists(a.LogFile));

            var b = results.Single(r => r.Folder == nothing);
            Assert.False(b.Added);
            Assert.Equal("no music video found (rejected: live x3)", b.Reason);

            var c = results.Single(r => r.Folder == sng);
            Assert.False(c.Added);
            Assert.Equal("it isn't an unpacked chart or a CON", c.Reason);
        }
    }
}
