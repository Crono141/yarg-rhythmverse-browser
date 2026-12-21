using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YargSongBrowser.Downloads;

namespace YargSongBrowser.Manage
{
    /// <summary>
    /// The file work behind the Library screen: removing songs to the Removed Songs folder and back, deleting them for
    /// good, deleting a video, and moving downloads to a new folder. Plain file operations, off the main thread.
    /// Moves keep each file's last-write time (YARG refuses a song whose files' times changed since it was scanned).
    /// </summary>
    public static class LibraryFiles
    {
        public const string RemovedFolderName = "Removed Songs";

        // ------------------------------------------------------------ where removed songs go

        /// <summary>
        /// The Removed Songs folder: the player's setting if given, else beside the download folder, else in the home
        /// folder; never inside a folder YARG scans (or its songs would stay in the library). Null if every choice is.
        /// </summary>
        public static string RemovedFolder(string setting, string downloadFolder, string home, IEnumerable<string> scanned)
        {
            var scannedList = scanned.Where(s => !string.IsNullOrEmpty(s)).ToList();
            bool Scanned(string folder) => scannedList.Any(s => DownloadFolderRules.IsSameOrInside(folder, s));

            if (!string.IsNullOrWhiteSpace(setting)) return Scanned(setting.Trim()) ? null : setting.Trim();
            var candidates = new List<string>();
            string parent = string.IsNullOrEmpty(downloadFolder) ? null : Path.GetDirectoryName(downloadFolder.TrimEnd('/', '\\'));
            if (!string.IsNullOrEmpty(parent)) candidates.Add(Path.Combine(parent, RemovedFolderName));
            if (!string.IsNullOrEmpty(home)) candidates.Add(Path.Combine(home, "YARG " + RemovedFolderName));
            return candidates.FirstOrDefault(c => !Scanned(c));
        }

        // ------------------------------------------------------------ removing and restoring

        /// <summary>
        /// Moves a song to <paramref name="removedFolder"/>. A CON takes every song in it along
        /// (<paramref name="packSongs"/>), with each one's own video beside it; they go together into a folder named for
        /// the CON. Throws <see cref="IOException"/> with the reason if the song can't be moved; nothing is moved then.
        /// </summary>
        public static RemovedSong Remove(LibrarySong song, IReadOnlyList<LibrarySong> packSongs, string removedFolder, DateTime now)
        {
            string path = song.RemovablePath;
            if (!File.Exists(path) && !Directory.Exists(path)) throw new IOException("its files aren't there any more");
            Directory.CreateDirectory(removedFolder);

            var removed = new RemovedSong
            {
                Id = Guid.NewGuid().ToString("N"),
                Artist = song.Artist,
                Title = song.Title,
                Charter = song.Charter,
                Kind = song.Kind,
                At = now,
            };
            if (song.Kind == SongKind.Con)
            {
                var pack = packSongs?.Where(s => s.Kind == SongKind.Con && SamePath(s.Location, song.Location)).ToList() ?? new List<LibrarySong>();
                if (!pack.Any(s => s.Key == song.Key)) pack.Add(song);
                removed.Songs = pack.Select(s => s.Display).ToList();
                if (pack.Count > 1)
                {
                    removed.Artist = "";
                    removed.Title = Path.GetFileName(path) + $" ({pack.Count} songs)";
                }
                string box = UniquePath(Path.Combine(removedFolder, Path.GetFileName(path)));
                Directory.CreateDirectory(box);
                try
                {
                    removed.Moved.Add(new MovedPath { From = path, To = MoveInto(path, box) });
                }
                catch (Exception)
                {
                    TryDeleteEmpty(box);
                    throw;
                }
                foreach (string video in pack.SelectMany(s => s.VideoFiles()).Distinct())
                {
                    try { removed.Moved.Add(new MovedPath { From = video, To = MoveInto(video, box) }); }
                    catch (Exception) { /* the video stays; it plays for nothing without its CON */ }
                }
            }
            else
            {
                removed.Moved.Add(new MovedPath { From = path, To = MoveInto(path, removedFolder) });
            }
            return removed;
        }

        /// <summary>
        /// Puts a removed song back where it was. Throws <see cref="IOException"/> if something else is there now; nothing
        /// is moved then.
        /// </summary>
        public static void Restore(RemovedSong removed)
        {
            foreach (var moved in removed.Moved)
            {
                if (File.Exists(moved.From) || Directory.Exists(moved.From))
                    throw new IOException($"something else is at {moved.From} now");
            }
            if (!File.Exists(removed.StoredPath) && !Directory.Exists(removed.StoredPath))
                throw new IOException($"it isn't in {Path.GetDirectoryName(removed.StoredPath)} any more");
            foreach (var moved in removed.Moved)
            {
                if (!File.Exists(moved.To) && !Directory.Exists(moved.To)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(moved.From) ?? ".");
                Move(moved.To, moved.From);
            }
            if (removed.Kind == SongKind.Con) TryDeleteEmpty(Path.GetDirectoryName(removed.StoredPath));
        }

        /// <summary>Deletes a removed song's files for good.</summary>
        public static void DeleteForGood(RemovedSong removed)
        {
            foreach (var moved in removed.Moved) Delete(moved.To);
            if (removed.Kind == SongKind.Con) TryDeleteEmpty(Path.GetDirectoryName(removed.StoredPath));
        }

        // ------------------------------------------------------------ videos

        /// <summary>The backup chvideo makes of song.ini before it first changes it.</summary>
        public const string ChvideoIniBackup = "song.ini.chvideo.bak";

        public sealed class VideoDeletion
        {
            public int Deleted;
            /// <summary>song.ini was put back as it was before chvideo changed it.</summary>
            public bool IniRestored;
            /// <summary>Why nothing was deleted, if so.</summary>
            public string Error;
        }

        /// <summary>
        /// Deletes the song's video: an unpacked chart's video file (and puts back the song.ini chvideo changed), or a CON
        /// song's video beside the CON. A .sng's video is inside it and can't be taken out.
        /// </summary>
        public static VideoDeletion DeleteVideo(LibrarySong song)
        {
            var result = new VideoDeletion();
            if (song.Kind == SongKind.Sng) { result.Error = "its video is inside the .sng file"; return result; }
            if (!song.CanTakeVideo) { result.Error = "it isn't an unpacked chart or a Rock Band song"; return result; }
            var files = song.VideoFiles();
            if (files.Count == 0)
            {
                result.Error = song.Kind == SongKind.Con && song.HasVideo() == true
                    ? "its video is shared with the other songs beside it"
                    : "it has no video";
                return result;
            }
            foreach (string file in files)
            {
                File.Delete(file);
                result.Deleted++;
            }
            if (song.Kind == SongKind.Folder)
            {
                string backup = Path.Combine(song.Location, ChvideoIniBackup);
                string ini = FindIni(song.Location);
                if (File.Exists(backup) && ini != null)
                {
                    File.Copy(backup, ini, overwrite: true);
                    File.Delete(backup);
                    result.IniRestored = true;
                }
            }
            return result;
        }

        private static string FindIni(string folder) =>
            Directory.EnumerateFiles(folder).FirstOrDefault(f => string.Equals(Path.GetFileName(f), "song.ini", StringComparison.OrdinalIgnoreCase));

        // ------------------------------------------------------------ moving the download folder

        /// <summary>The downloads in a folder: each entry with a <c>song-browser.json</c>.</summary>
        public static List<string> DownloadsIn(string folder)
        {
            if (!Directory.Exists(folder)) return new List<string>();
            return Directory.EnumerateDirectories(folder).Where(d => File.Exists(Path.Combine(d, InstallRecord.FileName))).ToList();
        }

        public sealed class FolderMoveResult
        {
            public int Moved;
            /// <summary>Downloads left behind because the new folder has one of the same name.</summary>
            public List<string> Skipped = new List<string>();
            /// <summary>Downloads that couldn't be moved, with why.</summary>
            public List<string> Failed = new List<string>();
            /// <summary>Anything still in the old folder (other than hidden files): it can't be dropped from YARG's folders.</summary>
            public bool OldFolderHasSongs;
        }

        /// <summary>
        /// Moves every download from <paramref name="from"/> into <paramref name="to"/>, one at a time, calling
        /// <paramref name="progress"/> with how many are done. Anything that isn't a download stays.
        /// </summary>
        public static FolderMoveResult MoveDownloads(string from, string to, Action<int, int> progress = null)
        {
            var result = new FolderMoveResult();
            var downloads = DownloadsIn(from);
            Directory.CreateDirectory(to);
            int done = 0;
            foreach (string download in downloads)
            {
                string target = Path.Combine(to, Path.GetFileName(download));
                try
                {
                    if (File.Exists(target) || Directory.Exists(target)) result.Skipped.Add(Path.GetFileName(download));
                    else
                    {
                        Move(download, target);
                        result.Moved++;
                    }
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    result.Failed.Add(Path.GetFileName(download) + ": " + e.Message);
                }
                progress?.Invoke(++done, downloads.Count);
            }
            result.OldFolderHasSongs = Directory.Exists(from) &&
                                       Directory.EnumerateFileSystemEntries(from).Any(e => !Path.GetFileName(e).StartsWith("."));
            return result;
        }

        // ------------------------------------------------------------ moving files

        /// <summary>Moves a file or folder into <paramref name="folder"/>, under a free name; returns where it went.</summary>
        public static string MoveInto(string path, string folder)
        {
            string target = UniquePath(Path.Combine(folder, Path.GetFileName(path.TrimEnd('/', '\\'))));
            Move(path, target);
            return target;
        }

        /// <summary>
        /// Moves a file or folder. Across drives, where a rename can't, it's copied (keeping last-write times) and then
        /// the original deleted; a copy that fails is cleaned up and the original left.
        /// </summary>
        public static void Move(string from, string to)
        {
            bool folder = Directory.Exists(from);
            try
            {
                if (folder) Directory.Move(from, to);
                else File.Move(from, to);
                return;
            }
            catch (IOException) when (!File.Exists(to) && !Directory.Exists(to) && (File.Exists(from) || Directory.Exists(from)))
            {
                // Probably another drive: copy instead.
            }
            try
            {
                if (folder) CopyFolder(from, to);
                else CopyFile(from, to);
            }
            catch (Exception)
            {
                try { Delete(to); } catch (Exception) { /* leave the partial copy */ }
                throw;
            }
            Delete(from);
        }

        private static void CopyFile(string from, string to)
        {
            File.Copy(from, to);
            File.SetLastWriteTimeUtc(to, File.GetLastWriteTimeUtc(from));
        }

        private static void CopyFolder(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string file in Directory.EnumerateFiles(from)) CopyFile(file, Path.Combine(to, Path.GetFileName(file)));
            foreach (string dir in Directory.EnumerateDirectories(from)) CopyFolder(dir, Path.Combine(to, Path.GetFileName(dir)));
            Directory.SetLastWriteTimeUtc(to, Directory.GetLastWriteTimeUtc(from));
        }

        private static void Delete(string path)
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            else if (File.Exists(path)) File.Delete(path);
        }

        private static void TryDeleteEmpty(string folder)
        {
            try
            {
                if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                    Directory.Delete(folder);
            }
            catch (Exception)
            {
                // Left: an empty folder does no harm.
            }
        }

        /// <summary><paramref name="path"/>, or with " (2)", " (3)"... added before its extension until nothing is there.</summary>
        public static string UniquePath(string path)
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return path;
            string folder = Path.GetDirectoryName(path) ?? "";
            string name = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
            // A CON has no extension but may have dots in its name: only treat a short tail as an extension.
            if (ext.Length > 5 || ext.Contains(' ')) { name = Path.GetFileName(path); ext = ""; }
            for (int i = 2; ; i++)
            {
                string candidate = Path.Combine(folder, $"{name} ({i}){ext}");
                if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
            }
        }

        private static bool SamePath(string a, string b) => DownloadFolderRules.SamePath(a, b);
    }
}
