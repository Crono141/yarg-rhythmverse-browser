using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using SharpCompress.Common;
using SharpCompress.Readers;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Downloads
{
    /// <summary>Runs a program and returns its exit code and output (stdout and stderr together).</summary>
    public delegate (int ExitCode, string Output) ProgramRunner(string program, IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string> environment);

    /// <summary>What a run of chvideo needs from the tools set up for it: kept up to date, and fixed when YouTube changes.</summary>
    public interface IVideoToolsUpkeep
    {
        /// <summary>Before a run: updates the tools if the weekly update is due. Off the main thread.</summary>
        void BeforeRun();

        /// <summary>
        /// After a run that added no video: if its output looks like YouTube changed (what an update fixes), updates the
        /// tools once and returns true, so the run is tried again.
        /// </summary>
        bool AfterFailure(string output);
    }

    /// <summary>
    /// The music video tools the plugin sets up itself, when the player says yes (1.6.0, Crono141, 2026-12-21), so a
    /// machine needs nothing installed for music videos and the zip stays small:
    ///
    /// <list type="number">
    /// <item>uv (Astral's Python installer, one program) from its GitHub releases;</item>
    /// <item>uv downloads its own Python and installs chvideo with its dependencies (numpy, scipy, yt-dlp, deno) into a
    /// venv here; the system's Python is never used or changed;</item>
    /// <item>FFmpeg: the system's if it has <c>ffmpeg</c> and <c>ffprobe</c> with the VP8 encoder, else a static LGPL
    /// build (BtbN's FFmpeg-Builds on GitHub).</item>
    /// </list>
    ///
    /// Everything lives in <see cref="Root"/> (the shared plugin data folder, which YARG updates don't touch): deleting it
    /// removes it all. Updating reinstalls chvideo with the newest yt-dlp, which is what fixes YouTube breaking it: weekly
    /// if the player leaves that on, and at once when a run fails the way a YouTube change makes it fail.
    /// </summary>
    public sealed class VideoTools : IVideoToolsUpkeep
    {
        /// <summary>
        /// chvideo with --skip-video, from Crono141's fork until it's in chvideo itself. A GitHub archive, so git isn't
        /// needed.
        /// </summary>
        public const string ChvideoSpec = "chvideo @ https://github.com/Crono141/chvideo/archive/refs/heads/skip-video.zip";

        public const string PythonVersion = "3.13";

        /// <summary>How big the setup is on disk, for the question asked first (checked on Linux: 442 MB with the system's FFmpeg).</summary>
        public const string SizeText = "450 to 650 MB";

        public static readonly TimeSpan UpdateEvery = TimeSpan.FromDays(7);

        private readonly bool _windows;
        private readonly Architecture _arch;
        private readonly HttpClient _http;
        private readonly ProgramRunner _run;
        private readonly object _lock = new object();
        private bool _updatedAfterFailure;

        /// <summary>Whether to update weekly and after a YouTube failure (the player's setting).</summary>
        public Func<bool> AutoUpdate = () => true;

        /// <summary>Lines for the log.</summary>
        public Action<string> Log = _ => { };

        public VideoTools(string root, bool windows, Architecture arch, HttpClient http, ProgramRunner run = null)
        {
            Root = root;
            _windows = windows;
            _arch = arch;
            _http = http;
            _run = run ?? Run;
        }

        public string Root { get; }

        private string Exe(string name) => _windows ? name + ".exe" : name;

        public string UvPath => Path.Combine(Root, Exe("uv"));
        public string BinFolder => Path.Combine(Root, "bin");
        public string ChvideoPath => Path.Combine(BinFolder, Exe("chvideo"));
        public string FfmpegFolder => Path.Combine(Root, "ffmpeg");
        private string StatePath => Path.Combine(Root, "tools.json");

        // ------------------------------------------------------------ state

        private sealed class State
        {
            [JsonProperty("installed_at")] public DateTime? InstalledAt;
            [JsonProperty("updated_at")] public DateTime? UpdatedAt;
            /// <summary>"system" or "bundled".</summary>
            [JsonProperty("ffmpeg")] public string Ffmpeg = "";
            [JsonProperty("chvideo")] public string Chvideo = "";
        }

        private State ReadState()
        {
            try
            {
                return File.Exists(StatePath) ? JsonConvert.DeserializeObject<State>(File.ReadAllText(StatePath)) ?? new State() : new State();
            }
            catch (Exception e) when (e is IOException || e is JsonException || e is UnauthorizedAccessException)
            {
                return new State();
            }
        }

        private void WriteState(State state)
        {
            Directory.CreateDirectory(Root);
            File.WriteAllText(StatePath, JsonConvert.SerializeObject(state, Formatting.Indented));
        }

        /// <summary>Set up and usable: chvideo is there, and so is the FFmpeg it was set up with.</summary>
        public bool IsInstalled
        {
            get
            {
                var state = ReadState();
                if (state.InstalledAt == null || !File.Exists(ChvideoPath)) return false;
                return state.Ffmpeg != "bundled" || File.Exists(Path.Combine(FfmpegFolder, Exe("ffmpeg")));
            }
        }

        /// <summary>When the tools were last installed or updated; null if never.</summary>
        public DateTime? LastUpdated
        {
            get
            {
                var state = ReadState();
                return state.UpdatedAt ?? state.InstalledAt;
            }
        }

        /// <summary>The bundled FFmpeg, or null when the system's is used.</summary>
        public string BundledFfmpeg => ReadState().Ffmpeg == "bundled" ? Path.Combine(FfmpegFolder, Exe("ffmpeg")) : null;

        /// <summary>
        /// What chvideo runs with: the bundled FFmpeg (if any) first on PATH, so chvideo's own <c>ffmpeg</c> and
        /// <c>ffprobe</c> calls find it.
        /// </summary>
        public IReadOnlyDictionary<string, string> RunEnvironment(string currentPath)
        {
            var env = new Dictionary<string, string>(StringComparer.Ordinal);
            if (BundledFfmpeg != null)
                env["PATH"] = FfmpegFolder + (_windows ? ";" : ":") + (currentPath ?? "");
            return env;
        }

        /// <summary>uv's own folders, inside <see cref="Root"/>, so it neither reads nor changes anything of the player's.</summary>
        public IReadOnlyDictionary<string, string> UvEnvironment() => new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["UV_TOOL_DIR"] = Path.Combine(Root, "tools"),
            ["UV_TOOL_BIN_DIR"] = BinFolder,
            ["UV_PYTHON_INSTALL_DIR"] = Path.Combine(Root, "python"),
            ["UV_CACHE_DIR"] = Path.Combine(Root, "cache"),
            ["UV_PYTHON_PREFERENCE"] = "only-managed",
            ["UV_NO_CONFIG"] = "1",
            ["UV_NO_MODIFY_PATH"] = "1",
        };

        // ------------------------------------------------------------ where things come from

        /// <summary>uv's release file for this system: the static (musl) build on Linux, so it runs on any distribution.</summary>
        public static string UvUrl(bool windows, Architecture arch)
        {
            string cpu = arch == Architecture.Arm64 ? "aarch64" : "x86_64";
            string file = windows ? $"uv-{cpu}-pc-windows-msvc.zip" : $"uv-{cpu}-unknown-linux-musl.tar.gz";
            return "https://github.com/astral-sh/uv/releases/latest/download/" + file;
        }

        /// <summary>BtbN's static LGPL FFmpeg build for this system (it includes libvpx, the VP8 encoder chvideo uses).</summary>
        public static string FfmpegUrl(bool windows, Architecture arch)
        {
            string platform = (windows ? "win" : "linux") + (arch == Architecture.Arm64 ? "arm64" : "64");
            string ext = windows ? ".zip" : ".tar.xz";
            return $"https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-{platform}-lgpl{ext}";
        }

        /// <summary>Whether this system can run the tools: 64-bit Linux or Windows, Intel/AMD or ARM.</summary>
        public static bool Supported(Architecture arch) => arch == Architecture.X64 || arch == Architecture.Arm64;

        // ------------------------------------------------------------ setting up

        public sealed class Outcome
        {
            public bool Ok;
            public string Error;
            /// <summary>Whether the system's FFmpeg is used.</summary>
            public bool SystemFfmpeg;
        }

        /// <summary>
        /// Sets everything up (or again, over what's there), reporting each step in words for the player. Off the main
        /// thread; takes minutes.
        /// </summary>
        public async Task<Outcome> SetupAsync(IProgress<string> progress, CancellationToken cancel = default)
        {
            if (!Supported(_arch)) return new Outcome { Error = "music videos need a 64-bit computer" };
            try
            {
                Directory.CreateDirectory(Root);
                progress?.Report("downloading uv");
                await DownloadUvAsync(cancel).ConfigureAwait(false);

                progress?.Report("installing chvideo and Python (a few minutes)");
                string error = InstallChvideo(update: false);
                if (error != null) return new Outcome { Error = error };

                var state = ReadState();
                bool system = SystemFfmpegWorks();
                if (system)
                {
                    state.Ffmpeg = "system";
                }
                else
                {
                    progress?.Report("downloading FFmpeg");
                    await DownloadFfmpegAsync(cancel).ConfigureAwait(false);
                    string ffmpeg = Path.Combine(FfmpegFolder, Exe("ffmpeg"));
                    if (!HasVp8(ffmpeg)) return new Outcome { Error = "the FFmpeg downloaded can't make VP8 videos" };
                    state.Ffmpeg = "bundled";
                }
                state.InstalledAt = DateTime.UtcNow;
                state.UpdatedAt = DateTime.UtcNow;
                state.Chvideo = ChvideoSpec;
                WriteState(state);
                CleanCache();
                return new Outcome { Ok = true, SystemFfmpeg = system };
            }
            catch (Exception e) when (e is IOException || e is HttpRequestException || e is UnauthorizedAccessException ||
                                      e is InvalidOperationException || e is TaskCanceledException || e is InvalidFormatException ||
                                      e is System.ComponentModel.Win32Exception)
            {
                return new Outcome { Error = e.Message };
            }
        }

        /// <summary>
        /// Reinstalls chvideo with the newest yt-dlp and other dependencies (the fix when YouTube changes). Null if it
        /// worked, else why not. Off the main thread.
        /// </summary>
        public string Update()
        {
            lock (_lock)
            {
                if (!File.Exists(UvPath)) return "the music video tools aren't set up";
                string error = InstallChvideo(update: true);
                if (error != null) return error;
                var state = ReadState();
                state.UpdatedAt = DateTime.UtcNow;
                WriteState(state);
                CleanCache();
                return null;
            }
        }

        public bool UpdateDue(DateTime now) => IsInstalled && (LastUpdated == null || now - LastUpdated.Value >= UpdateEvery);

        public void BeforeRun()
        {
            if (!AutoUpdate() || !UpdateDue(DateTime.UtcNow)) return;
            Log("Updating the music video tools (weekly).");
            string error = Update();
            Log(error == null ? "Music video tools updated." : "Updating the music video tools failed: " + error);
        }

        public bool AfterFailure(string output)
        {
            if (!AutoUpdate() || !IsInstalled || !LooksLikeYouTubeChanged(output)) return false;
            lock (_lock)
            {
                if (_updatedAfterFailure) return false; // once a session: if it didn't help, it won't help again
                _updatedAfterFailure = true;
            }
            Log("chvideo's YouTube access failed; updating the music video tools and trying again.");
            string error = Update();
            Log(error == null ? "Music video tools updated." : "Updating the music video tools failed: " + error);
            return error == null;
        }

        /// <summary>
        /// chvideo's output shows yt-dlp failing the way it does when YouTube changes its site, which a newer yt-dlp
        /// fixes. A song that simply has no video doesn't count.
        /// </summary>
        public static bool LooksLikeYouTubeChanged(string output)
        {
            if (string.IsNullOrEmpty(output)) return false;
            string[] signs =
            {
                "HTTP Error 403", "Sign in to confirm", "nsig extraction failed", "Unable to extract", "Requested format is not available",
                "Signature extraction failed", "n challenge", "Precondition check failed", "PO Token", "please report this issue on",
            };
            return signs.Any(s => output.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        // ------------------------------------------------------------ steps

        private async Task DownloadUvAsync(CancellationToken cancel)
        {
            string archive = Path.Combine(Root, "uv-download" + (_windows ? ".zip" : ".tar.gz"));
            try
            {
                await Fetch(UvUrl(_windows, _arch), archive, cancel).ConfigureAwait(false);
                ExtractFiles(archive, new[] { Exe("uv") }, Root);
            }
            finally
            {
                TryDelete(archive);
            }
            if (!File.Exists(UvPath)) throw new IOException("uv wasn't in its download");
            MakeExecutable(UvPath);
        }

        private async Task DownloadFfmpegAsync(CancellationToken cancel)
        {
            string archive = Path.Combine(Root, "ffmpeg-download" + (_windows ? ".zip" : ".tar.xz"));
            try
            {
                await Fetch(FfmpegUrl(_windows, _arch), archive, cancel).ConfigureAwait(false);
                Directory.CreateDirectory(FfmpegFolder);
                ExtractFiles(archive, new[] { Exe("ffmpeg"), Exe("ffprobe") }, FfmpegFolder);
            }
            finally
            {
                TryDelete(archive);
            }
            foreach (string tool in new[] { "ffmpeg", "ffprobe" })
            {
                string path = Path.Combine(FfmpegFolder, Exe(tool));
                if (!File.Exists(path)) throw new IOException(tool + " wasn't in FFmpeg's download");
                MakeExecutable(path);
            }
        }

        private async Task Fetch(string url, string destination, CancellationToken cancel)
        {
            if (!await FileFetch.TryFetchAsync(_http, url, null, destination, null, "GitHub", cancel).ConfigureAwait(false))
                throw new IOException("GitHub sent a web page instead of " + Path.GetFileName(new Uri(url).AbsolutePath));
        }

        /// <summary>uv installs (or with <paramref name="update"/>, reinstalls with the newest dependencies) chvideo. Null if it worked.</summary>
        private string InstallChvideo(bool update)
        {
            var args = new List<string> { "tool", "install", "--force", "--python", PythonVersion };
            if (update) args.AddRange(new[] { "--reinstall", "--upgrade" });
            args.Add(ChvideoSpec);
            var (exit, output) = _run(UvPath, args, UvEnvironment());
            Log("uv " + string.Join(" ", args) + ":\n" + output);
            if (exit != 0 || !File.Exists(ChvideoPath))
            {
                string last = output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? "";
                return "installing chvideo failed" + (last.Length > 0 ? ": " + last : "");
            }
            return null;
        }

        /// <summary>uv's download cache: not needed once chvideo is installed (its files are copied or linked into the venv).</summary>
        private void CleanCache()
        {
            try { _run(UvPath, new[] { "cache", "clean" }, UvEnvironment()); }
            catch (Exception) { /* the cache just stays */ }
        }

        /// <summary>The system has ffmpeg with the VP8 encoder, and ffprobe.</summary>
        private bool SystemFfmpegWorks()
        {
            if (!HasVp8(Exe("ffmpeg"))) return false;
            try { return _run(Exe("ffprobe"), new[] { "-version" }, null).ExitCode == 0; }
            catch (Exception) { return false; }
        }

        private bool HasVp8(string ffmpeg)
        {
            try
            {
                var (exit, output) = _run(ffmpeg, new[] { "-hide_banner", "-encoders" }, null);
                return exit == 0 && HasVp8Encoder(output);
            }
            catch (Exception)
            {
                return false; // not there
            }
        }

        /// <summary>
        /// FFmpeg's encoder list (" V....D libvpx   libvpx VP8 (codec vp8)") names libvpx, the VP8 encoder, in its second
        /// column; libvpx-vp9 alone isn't enough.
        /// </summary>
        public static bool HasVp8Encoder(string encoders) =>
            (encoders ?? "").Split('\n').Any(l =>
            {
                var columns = l.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                return columns.Length > 1 && columns[1] == "libvpx";
            });

        /// <summary>Copies the named files (wherever they are in the archive) into <paramref name="folder"/>.</summary>
        public static void ExtractFiles(string archive, IReadOnlyCollection<string> names, string folder)
        {
            using (var stream = File.OpenRead(archive))
            using (var reader = ReaderFactory.OpenReader(stream, new ReaderOptions()))
            {
                while (reader.MoveToNextEntry())
                {
                    if (reader.Entry.IsDirectory) continue;
                    string name = Path.GetFileName((reader.Entry.Key ?? "").Replace('\\', '/'));
                    if (!names.Contains(name)) continue;
                    string target = Path.Combine(folder, name);
                    string temp = target + ".new";
                    using (var output = File.Create(temp)) reader.WriteEntryTo(output);
                    if (File.Exists(target)) File.Delete(target);
                    File.Move(temp, target);
                }
            }
        }

        private void MakeExecutable(string path)
        {
            if (_windows) return;
            _run("chmod", new[] { "755", path }, null);
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch (Exception) { /* left behind */ }
        }

        /// <summary>The real runner: waits for the program, at normal priority, with no window.</summary>
        public static (int ExitCode, string Output) Run(string program, IReadOnlyList<string> arguments,
            IReadOnlyDictionary<string, string> environment)
        {
            var start = new ProcessStartInfo(program, string.Join(" ", arguments.Select(Chvideo.Quote)))
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                CreateNoWindow = true,
            };
            if (environment != null)
                foreach (var pair in environment) start.EnvironmentVariables[pair.Key] = pair.Value;
            var output = new StringBuilder();
            using (var process = new Process { StartInfo = start })
            {
                process.OutputDataReceived += (_, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
                process.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
                process.Start();
                process.StandardInput.Close();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                process.WaitForExit();
                lock (output) return (process.ExitCode, output.ToString());
            }
        }
    }
}
