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
        public static string Find(string setting, string pathVariable, string home, bool windows, Func<string, bool> exists)
        {
            if (!string.IsNullOrWhiteSpace(setting))
            {
                string given = setting.Trim();
                if (given.StartsWith("~/") && !string.IsNullOrEmpty(home)) given = Path.Combine(home, given.Substring(2));
                return exists(given) ? given : null;
            }

            string file = windows ? Name + ".exe" : Name;
            var folders = (pathVariable ?? "").Split(windows ? ';' : ':').Where(p => p.Length > 0).ToList();
            if (!string.IsNullOrEmpty(home)) folders.Add(Path.Combine(home, ".local", "bin"));
            foreach (string folder in folders)
            {
                string candidate = Path.Combine(folder, file);
                if (exists(candidate)) return candidate;
            }
            return null;
        }

        public static IReadOnlyList<string> Arguments(string songFolder, VideoSettings settings)
        {
            var args = new List<string> { "auto", songFolder, "--yes" };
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
    /// process priority so a song being played isn't starved of CPU. Results wait in <see cref="TakeFinished"/> for the
    /// main thread.
    /// </summary>
    public sealed class VideoFinder
    {
        private readonly string _executable;
        private readonly string _logFolder;
        private readonly bool _inFlatpak;
        private readonly SemaphoreSlim _one = new SemaphoreSlim(1, 1);
        private readonly ConcurrentQueue<VideoResult> _finished = new ConcurrentQueue<VideoResult>();
        private readonly ConcurrentDictionary<string, bool> _queued = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);

        public VideoFinder(string executable, string logFolder, bool inFlatpak)
        {
            _executable = executable;
            _logFolder = logFolder;
            _inFlatpak = inFlatpak;
        }

        public string Executable => _executable;

        /// <summary>How many songs are waiting or being worked on.</summary>
        public int Pending => _queued.Count;

        public bool TakeFinished(out VideoResult result) => _finished.TryDequeue(out result);

        /// <summary>Queues a song folder. False if it's already queued.</summary>
        public bool Enqueue(string folder, string name, VideoSettings settings)
        {
            if (!_queued.TryAdd(folder, true)) return false;
            _ = Task.Run(() => RunAsync(folder, name, settings));
            return true;
        }

        private async Task RunAsync(string folder, string name, VideoSettings settings)
        {
            var result = new VideoResult { Folder = folder, Name = name };
            await _one.WaitAsync().ConfigureAwait(false);
            try
            {
                if (SongVideos.FoldersMissingVideo(folder).Count == 0)
                {
                    result.Reason = SongVideos.HasVideo(folder) ? "it already has one" : "it isn't an unpacked chart folder";
                    return;
                }

                string output = Run(folder, settings);
                result.LogFile = WriteLog(name, output);
                result.Added = SongVideos.FoldersMissingVideo(folder).Count == 0;
                if (!result.Added) result.Reason = Chvideo.FailureReason(output);
            }
            catch (Exception e)
            {
                result.Reason = "chvideo couldn't be started: " + e.Message;
            }
            finally
            {
                _one.Release();
                _queued.TryRemove(folder, out _);
                _finished.Enqueue(result);
            }
        }

        private string Run(string folder, VideoSettings settings)
        {
            var args = Chvideo.Arguments(folder, settings).Select(Chvideo.Quote);
            // Inside a Flatpak sandbox the host's chvideo, ffmpeg and yt-dlp aren't visible; ask the host to run it.
            string fileName = _inFlatpak ? "flatpak-spawn" : _executable;
            string arguments = string.Join(" ", _inFlatpak ? new[] { "--host", Chvideo.Quote(_executable) }.Concat(args) : args);

            var start = new ProcessStartInfo(fileName, arguments)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                CreateNoWindow = true,
            };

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
