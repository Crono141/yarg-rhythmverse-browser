using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using YargSongBrowser.Downloads;

namespace YargSongBrowser.Tests
{
    public class VideoToolsTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "sb-tools-" + Guid.NewGuid().ToString("N"));
        private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", "tools", name);

        public void Dispose()
        {
            try { Directory.Delete(_root, true); } catch { /* best effort */ }
        }

        /// <summary>GitHub, serving the stand-in archives.</summary>
        private sealed class FakeGitHub : HttpMessageHandler
        {
            public readonly List<string> Asked = new List<string>();

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
            {
                string url = request.RequestUri.ToString();
                Asked.Add(url);
                string file = url.EndsWith(".tar.gz") ? "uv.tar.gz" : url.EndsWith(".tar.xz") ? "ffmpeg.tar.xz" : null;
                if (file == null) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                var content = new ByteArrayContent(File.ReadAllBytes(Fixture(file)));
                content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
            }
        }

        /// <summary>The programs setup runs: uv "installs" chvideo, FFmpeg answers with or without VP8.</summary>
        private sealed class FakePrograms
        {
            public readonly List<string> Calls = new List<string>();
            public bool SystemVp8;
            public bool BundledVp8 = true;
            public int UvExit;

            public (int, string) Run(string program, IReadOnlyList<string> args, IReadOnlyDictionary<string, string> env)
            {
                Calls.Add(Path.GetFileName(program) + " " + string.Join(" ", args));
                switch (Path.GetFileName(program))
                {
                    case "uv":
                        if (args[0] == "tool" && UvExit == 0)
                        {
                            Directory.CreateDirectory(env["UV_TOOL_BIN_DIR"]);
                            File.WriteAllText(Path.Combine(env["UV_TOOL_BIN_DIR"], "chvideo"), "");
                        }
                        return (args[0] == "tool" ? UvExit : 0, UvExit == 0 ? "Installed 1 executable: chvideo" : "error: no matching distribution");
                    case "ffmpeg":
                        bool bundled = Path.IsPathRooted(program);
                        bool vp8 = bundled ? BundledVp8 : SystemVp8;
                        if (!bundled && !SystemVp8 && program == "ffmpeg") throw new System.ComponentModel.Win32Exception("not found");
                        return (0, " V....D libvpx-vp9           libvpx VP9\n" + (vp8 ? " V....D libvpx               libvpx VP8 (codec vp8)\n" : ""));
                    case "ffprobe":
                        return (0, "ffprobe version 7");
                    default:
                        return (0, "");
                }
            }
        }

        private VideoTools Tools(FakePrograms programs, FakeGitHub github) =>
            new VideoTools(_root, windows: false, Architecture.X64, new HttpClient(github), programs.Run);

        [Fact]
        public async Task SetupInstallsUvChvideoAndABundledFfmpegWhenTheSystemHasNone()
        {
            var programs = new FakePrograms();
            var github = new FakeGitHub();
            var tools = Tools(programs, github);
            Assert.False(tools.IsInstalled);

            var steps = new List<string>();
            var outcome = await tools.SetupAsync(new SyncProgress(steps));

            Assert.True(outcome.Ok, outcome.Error);
            Assert.False(outcome.SystemFfmpeg);
            Assert.True(tools.IsInstalled);
            Assert.Equal("fake uv", File.ReadAllText(tools.UvPath));
            Assert.Equal("fake ffmpeg", File.ReadAllText(Path.Combine(tools.FfmpegFolder, "ffmpeg")));
            Assert.True(File.Exists(Path.Combine(tools.FfmpegFolder, "ffprobe")));
            Assert.False(File.Exists(Path.Combine(tools.FfmpegFolder, "ffmpeg.html")));
            Assert.Equal(new[] { VideoTools.UvUrl(false, Architecture.X64), VideoTools.FfmpegUrl(false, Architecture.X64) }, github.Asked);
            Assert.Contains("uv tool install --force --python 3.13 " + VideoTools.ChvideoSpec, programs.Calls);
            Assert.Contains("uv cache clean", programs.Calls);
            Assert.Contains(programs.Calls, c => c.StartsWith("chmod 755 ") && c.EndsWith("/uv"));
            Assert.Equal(new[] { "downloading uv", "installing chvideo and Python (a few minutes)", "downloading FFmpeg" }, steps);
            Assert.Equal(tools.FfmpegFolder + ":/usr/bin", tools.RunEnvironment("/usr/bin")["PATH"]);
            Assert.DoesNotContain(Directory.EnumerateFiles(_root), f => f.Contains("-download"));
        }

        [Fact]
        public async Task TheSystemsFfmpegIsUsedWhenItCanMakeVp8()
        {
            var programs = new FakePrograms { SystemVp8 = true };
            var github = new FakeGitHub();
            var tools = Tools(programs, github);
            var outcome = await tools.SetupAsync(null);
            Assert.True(outcome.Ok, outcome.Error);
            Assert.True(outcome.SystemFfmpeg);
            Assert.Single(github.Asked);
            Assert.Null(tools.BundledFfmpeg);
            Assert.Empty(tools.RunEnvironment("/usr/bin"));
        }

        [Fact]
        public async Task AFailedChvideoInstallSaysWhyAndLeavesItNotSetUp()
        {
            var tools = Tools(new FakePrograms { UvExit = 2 }, new FakeGitHub());
            var outcome = await tools.SetupAsync(null);
            Assert.False(outcome.Ok);
            Assert.Equal("installing chvideo failed: error: no matching distribution", outcome.Error);
            Assert.False(tools.IsInstalled);
        }

        [Fact]
        public async Task AnFfmpegWithoutVp8IsRefused()
        {
            var tools = Tools(new FakePrograms { BundledVp8 = false }, new FakeGitHub());
            var outcome = await tools.SetupAsync(null);
            Assert.False(outcome.Ok);
            Assert.Equal("the FFmpeg downloaded can't make VP8 videos", outcome.Error);
            Assert.False(tools.IsInstalled);
        }

        [Fact]
        public async Task UpdatingReinstallsWithTheNewestDependencies()
        {
            var programs = new FakePrograms { SystemVp8 = true };
            var tools = Tools(programs, new FakeGitHub());
            await tools.SetupAsync(null);
            programs.Calls.Clear();
            Assert.Null(tools.Update());
            Assert.Equal("uv tool install --force --python 3.13 --reinstall --upgrade " + VideoTools.ChvideoSpec, programs.Calls[0]);
        }

        [Fact]
        public async Task AYouTubeFailureUpdatesOnceASessionAndOnlyWhenAllowed()
        {
            var programs = new FakePrograms { SystemVp8 = true };
            var tools = Tools(programs, new FakeGitHub());
            await tools.SetupAsync(null);

            Assert.False(tools.AfterFailure("  Song  ->  FAILED: no music video found"));
            tools.AutoUpdate = () => false;
            Assert.False(tools.AfterFailure("ERROR: [youtube] abc: Sign in to confirm you're not a bot"));
            tools.AutoUpdate = () => true;
            Assert.True(tools.AfterFailure("ERROR: [youtube] abc: Sign in to confirm you're not a bot"));
            Assert.False(tools.AfterFailure("ERROR: unable to download video data: HTTP Error 403: Forbidden"));
        }

        [Fact]
        public async Task TheWeeklyUpdateRunsOnlyWhenDue()
        {
            var programs = new FakePrograms { SystemVp8 = true };
            var tools = Tools(programs, new FakeGitHub());
            Assert.False(tools.UpdateDue(DateTime.UtcNow)); // not set up
            await tools.SetupAsync(null);
            Assert.False(tools.UpdateDue(DateTime.UtcNow.AddDays(6)));
            Assert.True(tools.UpdateDue(DateTime.UtcNow.AddDays(8)));
            programs.Calls.Clear();
            tools.BeforeRun();
            Assert.Empty(programs.Calls);
        }

        [Fact]
        public void UvKeepsItsFilesInTheToolsFolder()
        {
            var tools = new VideoTools("/data/YargPlugins/tools/video", false, Architecture.X64, new HttpClient());
            var env = tools.UvEnvironment();
            Assert.Equal("/data/YargPlugins/tools/video/bin", env["UV_TOOL_BIN_DIR"]);
            Assert.Equal("/data/YargPlugins/tools/video/python", env["UV_PYTHON_INSTALL_DIR"]);
            Assert.Equal("only-managed", env["UV_PYTHON_PREFERENCE"]);
            Assert.All(env.Where(e => e.Key.EndsWith("_DIR")), e => Assert.StartsWith("/data/YargPlugins/tools/video", e.Value));
            Assert.Equal("/data/YargPlugins/tools/video/bin/chvideo", tools.ChvideoPath);
        }

        [Theory]
        [InlineData(false, Architecture.X64, "https://github.com/astral-sh/uv/releases/latest/download/uv-x86_64-unknown-linux-musl.tar.gz",
            "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-linux64-lgpl.tar.xz")]
        [InlineData(false, Architecture.Arm64, "https://github.com/astral-sh/uv/releases/latest/download/uv-aarch64-unknown-linux-musl.tar.gz",
            "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-linuxarm64-lgpl.tar.xz")]
        [InlineData(true, Architecture.X64, "https://github.com/astral-sh/uv/releases/latest/download/uv-x86_64-pc-windows-msvc.zip",
            "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-lgpl.zip")]
        public void DownloadsComeFromTheToolsOwnReleases(bool windows, Architecture arch, string uv, string ffmpeg)
        {
            Assert.Equal(uv, VideoTools.UvUrl(windows, arch));
            Assert.Equal(ffmpeg, VideoTools.FfmpegUrl(windows, arch));
        }

        [Fact]
        public void Only64BitSystemsAreSupported()
        {
            Assert.True(VideoTools.Supported(Architecture.X64));
            Assert.True(VideoTools.Supported(Architecture.Arm64));
            Assert.False(VideoTools.Supported(Architecture.X86));
        }

        [Fact]
        public void Vp8IsToldApartFromVp9()
        {
            Assert.True(VideoTools.HasVp8Encoder(" V....D libvpx               libvpx VP8 (codec vp8)\n V....D libvpx-vp9  VP9"));
            Assert.False(VideoTools.HasVp8Encoder(" V....D libvpx-vp9           libvpx VP9 (codec vp9)"));
            Assert.False(VideoTools.HasVp8Encoder(null));
        }

        [Fact]
        public void YouTubeChangesAreToldApartFromSongsWithNoVideo()
        {
            Assert.True(VideoTools.LooksLikeYouTubeChanged("WARNING: [youtube] nsig extraction failed: Some formats may be missing"));
            Assert.True(VideoTools.LooksLikeYouTubeChanged("ERROR: Requested format is not available. Use --list-formats"));
            Assert.False(VideoTools.LooksLikeYouTubeChanged("  Band - Song  ->  FAILED: no music video found (rejected: doesn't look official)"));
            Assert.False(VideoTools.LooksLikeYouTubeChanged(""));
        }

        [Fact]
        public void TheRunnerPassesTheEnvironment()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;
            var (exit, output) = VideoTools.Run("sh", new[] { "-c", "echo $SB_TEST" }, new Dictionary<string, string> { ["SB_TEST"] = "hello there" });
            Assert.Equal(0, exit);
            Assert.Equal("hello there", output.Trim());
        }

        /// <summary>Progress that records at once (Progress&lt;T&gt; posts later).</summary>
        private sealed class SyncProgress : IProgress<string>
        {
            private readonly List<string> _steps;
            public SyncProgress(List<string> steps) { _steps = steps; }
            public void Report(string value) => _steps.Add(value);
        }
    }
}
