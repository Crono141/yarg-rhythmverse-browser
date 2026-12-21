using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace YargSongBrowser.Downloads
{
    /// <summary>How chvideo is asked to pick a video. Read once per song, when it's queued.</summary>
    public sealed class VideoSettings
    {
        /// <summary>Also take uploads that don't look official (fan re-uploads of old videos). chvideo's --allow-unofficial.</summary>
        public bool AllowFanUploads = true;

        /// <summary>Only videos available in at least this many lines; 0 for any. chvideo's --min-height.</summary>
        public int MinHeight = 480;

        /// <summary>The chvideo program, if the player gave one; otherwise it's looked for.</summary>
        public string Executable = "";

        /// <summary>
        /// Videos to leave out (links the player turned down): chvideo's --skip-video, which only Crono141's chvideo has
        /// so far. Ignored unless <see cref="VideoFinder.CanSkip"/>.
        /// </summary>
        public List<string> SkipVideos = new List<string>();
    }

    public sealed class VideoResult
    {
        public string Folder;
        public string Name;
        /// <summary>The song now has a video.</summary>
        public bool Added;
        /// <summary>Why not, in words for the player (chvideo's own reason where it gave one).</summary>
        public string Reason;
        public string LogFile;
        /// <summary>The video chvideo installed (its link), when it says.</summary>
        public string Source;
        /// <summary>For a song in a CON: the CON, and its sub name, which names its video.</summary>
        public string Con, SubName;
        /// <summary>For an unpacked chart or an extracted CON song: the song's own folder, which got the video.</summary>
        public string ChartFolder;

        /// <summary>
        /// chvideo changed the song's song.ini (an unpacked chart), so YARG must scan it again before it plays. A CON's
        /// video is beside it and an extracted CON's has no song.ini: neither needs that.
        /// </summary>
        public bool IniChanged;

        /// <summary>The song's key on the Library screen (<c>LibrarySong.Key</c>), for remembering which video it got.</summary>
        public string SongKey => Con != null ? Con + "|" + SubName : ChartFolder ?? Folder;
    }

    /// <summary>
    /// The music video files YARG plays from a song folder: <c>bg</c>, <c>background</c> or <c>video</c> with a video
    /// extension (YARG.Core's <c>SongEntry</c>: BACKGROUND_FILENAMES and VIDEO_EXTENSIONS).
    /// </summary>
    public static class SongVideos
    {
        private static readonly string[] Names = { "bg", "background", "video" };
        private static readonly string[] Extensions = { ".mp4", ".mov", ".webm", ".mkv" };

        public static bool IsVideoFile(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            string ext = Path.GetExtension(path);
            return Names.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) &&
                   Extensions.Any(e => string.Equals(e, ext, StringComparison.OrdinalIgnoreCase));
        }

        public static bool HasVideo(string songFolder) =>
            Directory.Exists(songFolder) && Directory.EnumerateFiles(songFolder).Any(IsVideoFile);

        /// <summary>
        /// A quick check, without opening any CON: an unpacked chart or an extracted CON song without a video, or a CON folder without a single
        /// video file (a pack may already have some of its songs' videos; the finder checks each song).
        /// </summary>
        public static bool MayNeedVideo(string folder) =>
            FoldersMissingVideo(folder).Count > 0 || ExConVideos.MayNeedVideo(folder) ||
            (ConVideos.ConsIn(folder).Count > 0 &&
             !Directory.EnumerateFiles(folder).Any(f => Extensions.Any(e => string.Equals(e, Path.GetExtension(f), StringComparison.OrdinalIgnoreCase))));

        /// <summary>
        /// The unpacked chart folders (a <c>song.ini</c>) under <paramref name="root"/>, itself included, that have no
        /// video. chvideo can only add a video to those: a .sng or a CON is a single file with nowhere to put one.
        /// </summary>
        public static List<string> FoldersMissingVideo(string root)
        {
            var found = new List<string>();
            if (!Directory.Exists(root)) return found;
            foreach (string folder in new[] { root }.Concat(Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)))
            {
                bool chart = Directory.EnumerateFiles(folder)
                    .Any(f => string.Equals(Path.GetFileName(f), "song.ini", StringComparison.OrdinalIgnoreCase));
                if (chart && !HasVideo(folder)) found.Add(folder);
            }
            return found;
        }
    }

    /// <summary>
    /// Running chvideo (https://github.com/shrunbr/chvideo, MIT) on a song: an external program the player installs,
    /// which searches YouTube for the song's music video, checks by audio that it's the same recording, syncs it to the
    /// chart and saves it as a VP8 <c>video.webm</c> in the song folder. The plugin only starts it; none of its code is
    /// here. Pointed at a single song folder, <c>chvideo auto</c> treats it as a library of one song.
    /// </summary>
    public static class Chvideo
    {
        public const string Name = "chvideo";

        /// <summary>
        /// The chvideo program: the setting if it names one; else on PATH; else where <c>uv tool install</c> puts it
        /// (<c>~/.local/bin</c>), which a game started from a launcher may not have on its PATH. Null if not found.
        /// </summary>
        public static string Find(string setting, string pathVariable, string home, bool windows, Func<string, bool> exists,
            string program = Name)
        {
            if (!string.IsNullOrWhiteSpace(setting))
            {
                string given = setting.Trim();
                if (given.StartsWith("~/") && !string.IsNullOrEmpty(home)) given = Path.Combine(home, given.Substring(2));
                return exists(given) ? given : null;
            }

            string file = windows ? program + ".exe" : program;
            var folders = (pathVariable ?? "").Split(windows ? ';' : ':').Where(p => p.Length > 0).ToList();
            if (!string.IsNullOrEmpty(home)) folders.Add(Path.Combine(home, ".local", "bin"));
            foreach (string folder in folders)
            {
                string candidate = Path.Combine(folder, file);
                if (exists(candidate)) return candidate;
            }
            return null;
        }

        public static IReadOnlyList<string> Arguments(string songFolder, VideoSettings settings, bool canSkip = false)
        {
            var args = new List<string> { "auto", songFolder, "--yes" };
            if (canSkip)
            {
                foreach (string video in settings.SkipVideos ?? new List<string>())
                {
                    if (string.IsNullOrWhiteSpace(video)) continue;
                    args.Add("--skip-video");
                    args.Add(video.Trim());
                }
            }
            if (settings.AllowFanUploads) args.Add("--allow-unofficial");
            if (settings.MinHeight > 0)
            {
                args.Add("--min-height");
                args.Add(settings.MinHeight.ToString());
            }
            return args;
        }

        /// <summary>
        /// One argument for a command line, quoted the way both Windows and Mono split it: in double quotes, with
        /// backslashes doubled only where they come before a quote.
        /// </summary>
        public static string Quote(string arg)
        {
            if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"', '\'' }) < 0) return arg;
            var sb = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in arg)
            {
                if (c == '\\')
                {
                    slashes++;
                    continue;
                }
                if (c == '"')
                {
                    sb.Append('\\', slashes * 2 + 1);
                    sb.Append('"');
                }
                else
                {
                    sb.Append('\\', slashes);
                    sb.Append(c);
                }
                slashes = 0;
            }
            sb.Append('\\', slashes * 2);
            sb.Append('"');
            return sb.ToString();
        }

        private static readonly Regex From = new Regex(@"^\s+from\s+(\S+)\s*$", RegexOptions.Multiline);

        /// <summary>
        /// The video chvideo installed, from the line it prints under each song in its summary
        /// ("        from https://www.youtube.com/watch?v=..."); null if it doesn't print one (older chvideo).
        /// </summary>
        public static string InstalledSource(string output)
        {
            var match = From.Match(output ?? "");
            return match.Success ? match.Groups[1].Value : null;
        }

        /// <summary>Whether chvideo's help for <c>auto</c> lists --skip-video.</summary>
        public static bool HelpListsSkip(string help) => (help ?? "").Contains("--skip-video");

        private static readonly Regex Failed = new Regex(@"->\s+FAILED:\s*(.+)$", RegexOptions.Multiline);

        /// <summary>
        /// Why chvideo added nothing, from its output: its plan line ("Song  ->  FAILED: no music video found (...)"),
        /// cut before the technical detail it sometimes appends. It exits with 0 either way.
        /// </summary>
        public static string FailureReason(string output)
        {
            var match = Failed.Match(output ?? "");
            if (match.Success)
            {
                string reason = match.Groups[1].Value.Trim();
                int detail = reason.IndexOf(": Unable", StringComparison.Ordinal);
                if (detail < 0) detail = reason.IndexOf(" (caused by", StringComparison.Ordinal);
                if (detail > 0) reason = reason.Substring(0, detail);
                return reason.Length > 160 ? reason.Substring(0, 157) + "..." : reason;
            }

            string last = (output ?? "").Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
            return string.IsNullOrEmpty(last) ? "chvideo added no video" : last;
        }
    }

    /// <summary>
    /// Finds music videos for downloaded songs with chvideo, one song at a time and off Unity's main thread, at a low
    /// process priority so a song being played isn't starved of CPU. <see cref="FindAsync"/>'s task completes with the
    /// results (one per song: a CON may hold several), on a worker thread.
    ///
    /// An unpacked chart folder is handed to chvideo as it is. A packed Rock Band CON can't be: chvideo reads a song.ini
    /// folder with Ogg stems. So for each song in the CON without a video, its audio is copied out of its mogg (only
    /// unencrypted ones) into a work folder with a small song.ini, chvideo runs there, and the video it makes is moved
    /// beside the CON as <c>&lt;subName&gt;.webm</c>, where YARG looks for it. The CON itself is never changed.
    /// </summary>
    public sealed class VideoFinder
    {
        private readonly string _executable;
        private readonly IReadOnlyDictionary<string, string> _environment;
        private readonly IVideoToolsUpkeep _upkeep;
        private readonly string _logFolder;
        private readonly bool _inFlatpak;
        private readonly IConFiles _conFiles;
        private readonly string _workRoot;
        private readonly string _ffmpeg;
        private readonly SemaphoreSlim _one = new SemaphoreSlim(1, 1);
        private readonly ConcurrentDictionary<string, Task<List<VideoResult>>> _queued =
            new ConcurrentDictionary<string, Task<List<VideoResult>>>(StringComparer.Ordinal);

        /// <param name="conFiles">Reads files inside CONs; null leaves CONs without videos.</param>
        /// <param name="ffmpeg">FFmpeg, which chvideo needs too, to mix a CON song's multitrack audio down to mono.</param>
        /// <param name="workRoot">
        /// Where a CON song's audio is unpacked for chvideo. It must be a folder chvideo can see too: inside a Flatpak
        /// sandbox the host doesn't see the sandbox's /tmp.
        /// </param>
        /// <param name="environment">Variables chvideo runs with (the bundled FFmpeg on PATH, for tools the plugin set up).</param>
        /// <param name="upkeep">Keeps tools the plugin set up current; null for a chvideo the player installed.</param>
        public VideoFinder(string executable, string logFolder, bool inFlatpak, IConFiles conFiles = null, string workRoot = null,
            string ffmpeg = "ffmpeg", IReadOnlyDictionary<string, string> environment = null, IVideoToolsUpkeep upkeep = null)
        {
            _environment = environment;
            _upkeep = upkeep;
            _ffmpeg = ffmpeg;
            _executable = executable;
            _logFolder = logFolder;
            _inFlatpak = inFlatpak;
            _conFiles = conFiles;
            _workRoot = workRoot ?? Path.Combine(Path.GetTempPath(), "YargSongBrowser-videos");
        }

        public string Executable => _executable;

        /// <summary>How many songs are waiting or being worked on.</summary>
        public int Pending => _queued.Count;

        /// <summary>Whether this folder (or this CON song) is waiting or being worked on.</summary>
        public bool IsQueued(string folder, string subName = null) => _queued.ContainsKey(QueueKey(folder, subName));

        private static string QueueKey(string folder, string subName) => string.IsNullOrEmpty(subName) ? folder : folder + "|" + subName;

        private bool _canSkip;

        /// <summary>
        /// Whether this chvideo can leave chosen videos out (--skip-video), which Find Different Video needs. Asked of
        /// chvideo (its help text) until it says yes, off the main thread.
        /// </summary>
        public bool CanSkip
        {
            get
            {
                // Only a yes is kept: a chvideo upgraded meanwhile (uv tool install ...) is noticed without a restart.
                if (_canSkip) return true;
                try { _canSkip = Chvideo.HelpListsSkip(RunProgram(_executable, new[] { "auto", "--help" })); }
                catch (Exception) { _canSkip = false; }
                return _canSkip;
            }
        }

        /// <summary>
        /// Queues a song folder and completes when it's been done: one result per song looked at. Asking again for a
        /// folder already queued gives the same task.
        /// </summary>
        /// <param name="onlyCon">For one song of a CON: the CON (in <paramref name="folder"/>). Other CONs are left.</param>
        /// <param name="onlySubName">With <paramref name="onlyCon"/>: the song's sub name. Its other songs are left.</param>
        public Task<List<VideoResult>> FindAsync(string folder, string name, VideoSettings settings, string onlyCon = null,
            string onlySubName = null)
        {
            if (onlyCon == null) onlySubName = null;
            var started = new TaskCompletionSource<bool>();
            string key = QueueKey(folder, onlySubName);
            var task = _queued.GetOrAdd(key, _ => RunAfter(started.Task, key, folder, name, settings, onlyCon, onlySubName));
            started.TrySetResult(true);
            return task;
        }

        // Started only once the task is in the dictionary, so a fast run can't remove it before it's added.
        private async Task<List<VideoResult>> RunAfter(Task started, string key, string folder, string name, VideoSettings settings,
            string onlyCon, string onlySubName)
        {
            await started.ConfigureAwait(false);
            await Task.Yield();
            return await RunAsync(key, folder, name, settings, onlyCon, onlySubName).ConfigureAwait(false);
        }

        private async Task<List<VideoResult>> RunAsync(string key, string folder, string name, VideoSettings settings, string onlyCon,
            string onlySubName)
        {
            var results = new List<VideoResult>();
            await _one.WaitAsync().ConfigureAwait(false);
            try
            {
                try { _upkeep?.BeforeRun(); }
                catch (Exception) { /* the tools as they are */ }
                if (onlyCon == null && SongVideos.FoldersMissingVideo(folder).Count > 0)
                {
                    var missing = SongVideos.FoldersMissingVideo(folder);
                    var result = new VideoResult { Folder = folder, Name = name, ChartFolder = missing[0] };
                    results.Add(result);
                    string output = Run(folder, settings);
                    if (SongVideos.FoldersMissingVideo(folder).Count > 0 && _upkeep?.AfterFailure(output) == true)
                        output = Run(folder, settings); // updated for a YouTube change: once more
                    result.LogFile = WriteLog(name, output);
                    result.Added = SongVideos.FoldersMissingVideo(folder).Count == 0;
                    if (result.Added)
                    {
                        result.IniChanged = true;
                        result.Source = Chvideo.InstalledSource(output);
                        result.ChartFolder = missing.FirstOrDefault(SongVideos.HasVideo) ?? missing[0];
                    }
                    else result.Reason = Chvideo.FailureReason(output);
                    return results;
                }

                // A packed CON (read through YARG's CON reader), or an extracted one (a songs.dta beside its song folders).
                bool onlyExCon = onlyCon != null && string.Equals(Path.GetFileName(onlyCon), ExConVideos.DtaName, StringComparison.OrdinalIgnoreCase);
                var cons = _conFiles == null || onlyExCon ? new List<string>()
                    : onlyCon != null ? (File.Exists(onlyCon) ? new List<string> { onlyCon } : new List<string>())
                    : ConVideos.ConsIn(folder);
                var lists = onlyExCon ? (File.Exists(onlyCon) ? new List<string> { onlyCon } : new List<string>())
                    : onlyCon != null ? new List<string>()
                    : ExConVideos.SongListsIn(folder);
                foreach (string con in cons) RunCon(folder, con, settings, results, onlySubName);
                foreach (string list in lists) RunExCon(folder, list, settings, results, onlySubName);
                if (results.Count == 0)
                {
                    results.Add(new VideoResult
                    {
                        Folder = folder,
                        Name = name,
                        Reason = SongVideos.HasVideo(folder) || cons.Count > 0 || lists.Count > 0 ? "it already has one" : "it isn't an unpacked chart or a CON",
                    });
                }
            }
            catch (Exception e)
            {
                results.Add(new VideoResult { Folder = folder, Name = name, Reason = "chvideo couldn't be started: " + e.Message });
            }
            finally
            {
                _one.Release();
                _queued.TryRemove(key, out _);
            }
            return results;
        }

        /// <summary>Every song in one CON that has no video yet: one result each.</summary>
        private void RunCon(string folder, string con, VideoSettings settings, List<VideoResult> results, string onlySubName)
        {
            List<DtaSong> songs;
            try
            {
                using (var dta = _conFiles.Open(con, "songs/songs.dta"))
                {
                    if (dta == null) throw new InvalidDataException("songs/songs.dta isn't in it");
                    var bytes = new MemoryStream();
                    dta.CopyTo(bytes);
                    songs = Dta.ReadSongs(bytes.ToArray());
                }
            }
            catch (Exception e)
            {
                results.Add(new VideoResult { Folder = folder, Name = Path.GetFileName(con), Reason = "its song list couldn't be read: " + e.Message });
                return;
            }

            foreach (var song in songs.Where(s => (onlySubName == null || s.SubName == onlySubName) && !ConVideos.HasVideo(con, s)))
            {
                var result = new VideoResult { Folder = folder, Name = song.Display, Con = con, SubName = song.SubName };
                results.Add(result);
                var dtaSong = song;
                RunMoggSong(result, () => _conFiles.Open(con, dtaSong.Location + ".mogg"), "its audio isn't in the CON", song,
                    ConVideos.VideoPath(con, song), settings);
            }
        }

        /// <summary>
        /// Every song of an extracted CON (<paramref name="dtaPath"/>, its songs.dta) that has no video yet: one result
        /// each. Its audio is read from <c>&lt;sub&gt;/&lt;sub&gt;.mogg</c> and the video saved in that folder as
        /// <c>video.webm</c>, where YARG plays it.
        /// </summary>
        private void RunExCon(string folder, string dtaPath, VideoSettings settings, List<VideoResult> results, string onlySubName)
        {
            List<DtaSong> songs;
            try
            {
                songs = ExConVideos.Read(dtaPath);
            }
            catch (Exception e)
            {
                results.Add(new VideoResult { Folder = folder, Name = Path.GetFileName(Path.GetDirectoryName(dtaPath)), Reason = "its song list couldn't be read: " + e.Message });
                return;
            }

            foreach (var song in songs.Where(s => onlySubName == null || s.SubName == onlySubName))
            {
                string songFolder = ExConVideos.SongFolder(dtaPath, song);
                if (!Directory.Exists(songFolder) || SongVideos.HasVideo(songFolder)) continue;
                var result = new VideoResult { Folder = folder, Name = song.Display, ChartFolder = songFolder, SubName = song.SubName };
                results.Add(result);
                string mogg = ExConVideos.MoggPath(dtaPath, song);
                RunMoggSong(result, () => File.Exists(mogg) ? File.OpenRead(mogg) : null, "its audio file isn't there", song,
                    Path.Combine(songFolder, "video.webm"), settings);
            }
        }

        /// <summary>
        /// One Rock Band song: its audio copied out of its mogg (only an unencrypted one) into a work folder with a small
        /// song.ini, mixed down when it has more than two channels, chvideo run there, and the video it makes copied to
        /// <paramref name="target"/> (with the video's own extension).
        /// </summary>
        private void RunMoggSong(VideoResult result, Func<Stream> openMogg, string noAudio, DtaSong song, string target, VideoSettings settings)
        {
            string work = Path.Combine(_workRoot, Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(work);
                try
                {
                    using (var mogg = openMogg())
                    using (var audioFile = File.Create(Path.Combine(work, "song.ogg")))
                    {
                        result.Reason = mogg == null ? noAudio : Mogg.ExtractOgg(mogg, audioFile);
                    }
                }
                catch (Exception e)
                {
                    result.Reason = "its audio couldn't be read: " + e.Message;
                }
                if (result.Reason != null) return;

                // chvideo decodes each audio file to mono with FFmpeg's -ac 1, which can't mix a mogg's 14 or so
                // unlabelled channels; mix them here instead (checked on a real CON, "Blood Brothers", 14 channels).
                string ogg = Path.Combine(work, "song.ogg");
                int channels = Vorbis.Channels(ogg);
                if (channels > 2)
                {
                    string mix = RunProgram(_ffmpeg, Vorbis.MixDownArguments(ogg, Path.Combine(work, "song.wav"), channels));
                    if (!File.Exists(Path.Combine(work, "song.wav")))
                    {
                        result.Reason = "its audio couldn't be mixed for syncing: " + Chvideo.FailureReason(mix);
                        return;
                    }
                    File.Delete(ogg);
                }

                File.WriteAllText(Path.Combine(work, "song.ini"),
                    "[song]\nname = " + song.Name + "\nartist = " + song.Artist + "\n");
                string output = Run(work, settings);
                string video = Directory.EnumerateFiles(work).FirstOrDefault(SongVideos.IsVideoFile);
                if (video == null && _upkeep?.AfterFailure(output) == true)
                {
                    output = Run(work, settings);
                    video = Directory.EnumerateFiles(work).FirstOrDefault(SongVideos.IsVideoFile);
                }
                result.LogFile = WriteLog(song.Display, output);

                if (video == null)
                {
                    result.Reason = Chvideo.FailureReason(output);
                    return;
                }
                File.Copy(video, Path.ChangeExtension(target, Path.GetExtension(video)), overwrite: false);
                result.Added = true;
                result.Source = Chvideo.InstalledSource(output);
            }
            catch (Exception e)
            {
                result.Reason = "chvideo couldn't be started: " + e.Message;
            }
            finally
            {
                try { Directory.Delete(work, recursive: true); } catch (Exception) { /* left for the next cleanup */ }
            }
        }

        private string Run(string folder, VideoSettings settings) =>
            RunProgram(_executable, Chvideo.Arguments(folder, settings, settings.SkipVideos?.Count > 0 && CanSkip));

        private string RunProgram(string program, IEnumerable<string> arguments)
        {
            var args = arguments.Select(Chvideo.Quote);
            // Inside a Flatpak sandbox the host's chvideo, ffmpeg and yt-dlp aren't visible; ask the host to run it.
            string fileName = _inFlatpak ? "flatpak-spawn" : program;
            string commandLine = string.Join(" ", _inFlatpak ? new[] { "--host", Chvideo.Quote(program) }.Concat(args) : args);

            var start = new ProcessStartInfo(fileName, commandLine)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                CreateNoWindow = true,
            };
            if (_environment != null)
                foreach (var pair in _environment) start.EnvironmentVariables[pair.Key] = pair.Value;

            var output = new StringBuilder();
            using (var process = new Process { StartInfo = start })
            {
                process.OutputDataReceived += (_, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
                process.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
                process.Start();
                process.StandardInput.Close(); // --yes answers every question; nothing else should wait for input
                TryLowerPriority(process);
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                process.WaitForExit();
                lock (output) return output.ToString();
            }
        }

        private static void TryLowerPriority(Process process)
        {
            try { process.PriorityClass = ProcessPriorityClass.BelowNormal; }
            catch (Exception) { /* not allowed or not supported here: it runs at normal priority */ }
        }

        private string WriteLog(string name, string output)
        {
            try
            {
                Directory.CreateDirectory(_logFolder);
                string file = Path.Combine(_logFolder, SongFolderName.Clean(name) + ".log");
                File.WriteAllText(file, output);
                return file;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
