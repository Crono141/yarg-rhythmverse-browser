using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using SharpCompress.Archives;
using SharpCompress.Common;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Downloads
{
    /// <summary>The downloaded file couldn't be installed (a web page instead of a song, a broken archive, ...).</summary>
    public sealed class InstallException : Exception
    {
        public InstallException(string message, Exception inner = null) : base(message, inner) { }
    }

    public sealed class InstallResult
    {
        public string Folder;
        public PayloadKind Kind;
        public int FilesWritten;
    }

    /// <summary>
    /// Puts a downloaded file into the songs folder: <c>&lt;root&gt;/&lt;Artist&gt; - &lt;Title&gt; [&lt;charter&gt;]/</c>, with a
    /// <c>song-browser.json</c>. CONs and .sng files are stored as they are (YARG reads them); zip, 7z and rar archives
    /// are unpacked. Everything is built in a staging folder first and moved into place at the end, so a failed or
    /// cancelled install never leaves half a song in the library. Re-installing (an update) replaces the old folder.
    ///
    /// A CON also goes through the external-processing hook (<see cref="IConConverter"/>) when one is present: the CON is
    /// converted into YARG's extracted layout and that tree is kept only when at least one song was actually
    /// processed; otherwise, and on any conversion failure, the CON is stored as it is. The hook never fails an
    /// install. See docs/LIBRARY.md.
    /// </summary>
    public sealed class Installer
    {
        /// <summary>
        /// Work folder inside the songs folder, on the same drive so the final move is instant. It's removed after each
        /// install; a YARG scan that happens to run meanwhile could see a half-built song there, which a rescan clears.
        /// </summary>
        public const string StagingFolderName = ".song-browser-staging";

        private static readonly HashSet<string> JunkNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".DS_Store", "Thumbs.db", "desktop.ini" };

        private readonly string _root;
        private readonly IConConverter _conConverter;
        private readonly Action<string> _log;

        /// <param name="songsRoot">The download folder.</param>
        /// <param name="conConverter">The external-processing hook for CON files, or null (CONs are stored as they are).</param>
        /// <param name="log">Optional one-line diagnostics (the plugin passes its logger).</param>
        /// <param name="bundledVideo">
        /// Whether a .sng was downloaded in its copy with a video inside (Chorus Encore's "Download Video Backgrounds"),
        /// recorded so the Downloads screen can say the song has a video.
        /// </param>
        public Installer(string songsRoot, IConConverter conConverter = null, Action<string> log = null, Func<SongFile, bool> bundledVideo = null)
        {
            _root = Path.GetFullPath(songsRoot);
            _conConverter = conConverter;
            _log = log;
            _bundledVideo = bundledVideo;
        }

        private readonly Func<SongFile, bool> _bundledVideo;

        public InstallResult Install(string payloadPath, SongFile song, CancellationToken cancel = default)
        {
            var kind = Payload.Detect(payloadPath);
            switch (kind)
            {
                case PayloadKind.Html:
                    throw new InstallException("The download is a web page, not the song file.");
                case PayloadKind.Unknown:
                    throw new InstallException("The download isn't a song file this plugin knows (not a CON, .sng, zip, 7z or rar).");
            }

            string staging = Path.Combine(_root, StagingFolderName, SongFolderName.Clean(song.FileId) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(staging);
            try
            {
                int files;
                ConInstall con = null;
                switch (kind)
                {
                    case PayloadKind.Con:
                        con = InstallCon(payloadPath, staging, song);
                        files = con.Files;
                        break;
                    case PayloadKind.Sng:
                        File.Copy(payloadPath, Path.Combine(staging, StoredFileName(song, kind)));
                        files = 1;
                        break;
                    default:
                        files = Extract(payloadPath, staging, cancel);
                        if (files == 0) throw new InstallException("The archive is empty.");
                        Flatten(staging);
                        break;
                }

                cancel.ThrowIfCancellationRequested();
                var record = InstallRecord.For(song, kind, DateTime.UtcNow);
                if (kind == PayloadKind.Sng && song.HasVideo && _bundledVideo?.Invoke(song) == true) record.BundledVideo = true;
                if (con != null && con.Converted)
                {
                    record.Converted = true;
                    record.ConversionWarnings = con.Warnings;
                }
                record.Write(staging);

                string target = TargetFolder(song);
                if (Directory.Exists(target)) Directory.Delete(target, recursive: true); // an update replaces the old copy
                Directory.Move(staging, target);
                return new InstallResult { Folder = target, Kind = kind, FilesWritten = files };
            }
            catch (InstallException)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e) when (e is IOException || e is InvalidOperationException || e is ArchiveException ||
                                      e is InvalidFormatException || e is UnauthorizedAccessException || e is NotSupportedException)
            {
                throw new InstallException($"Couldn't unpack the download: {e.Message}", e);
            }
            finally
            {
                TryDelete(staging);
                TryDeleteIfEmpty(Path.Combine(_root, StagingFolderName));
            }
        }

        /// <summary>
        /// Installs a CON. With the external-processing library available, the CON is converted into
        /// YARG's extracted-package layout; that tree is kept only when at least one song was actually
        /// processed - a CON that needed no processing is stored as it is, exactly as before the hook
        /// existed. Any conversion failure degrades to storing the CON, so the hook never fails an
        /// install.
        /// </summary>
        private ConInstall InstallCon(string payloadPath, string staging, SongFile song)
        {
            var result = new ConInstall();
            if (_conConverter != null && _conConverter.Available)
            {
                try
                {
                    ConConversion conversion = _conConverter.Convert(payloadPath, staging);
                    if (conversion.AnyProcessed && Directory.Exists(Path.Combine(staging, "songs")))
                    {
                        result.Files = CountFiles(staging);
                        result.Converted = true;
                        result.Warnings = conversion.Warnings;
                        return result;
                    }
                    // Nothing was processed: drop whatever the conversion wrote and store the CON.
                    TryDelete(Path.Combine(staging, "songs"));
                }
                catch (Exception e) when (e is ConConversionException || e is IOException ||
                                          e is UnauthorizedAccessException || e is InvalidOperationException)
                {
                    _log?.Invoke("CON conversion failed; storing the file as-is: " + e.Message);
                    TryDelete(Path.Combine(staging, "songs"));
                }
            }
            File.Copy(payloadPath, Path.Combine(staging, StoredFileName(song, PayloadKind.Con)));
            result.Files = 1;
            return result;
        }

        private sealed class ConInstall
        {
            public int Files;
            /// <summary>True when the extracted layout was kept (the CON was converted).</summary>
            public bool Converted;
            public List<string> Warnings;
        }

        private static int CountFiles(string folder)
        {
            int count = 0;
            foreach (string _ in Directory.GetFiles(folder, "*", SearchOption.AllDirectories)) count++;
            return count;
        }

        /// <summary>Deletes the staging folder a crash or forced quit left behind, so YARG never scans a half-built song.</summary>
        public void RemoveLeftovers() => TryDelete(Path.Combine(_root, StagingFolderName));

        /// <summary>The song's folder: its usual name, or with the file id added when another song has that name.</summary>
        public string TargetFolder(SongFile song)
        {
            string target = Path.Combine(_root, SongFolderName.For(song));
            if (!Directory.Exists(target)) return target;
            var existing = InstallRecord.Read(target);
            return existing == null || existing.Key == song.Key ? target : Path.Combine(_root, SongFolderName.WithId(song));
        }

        /// <summary>A CON keeps the name it had at its source; a .sng gets its extension.</summary>
        private static string StoredFileName(SongFile song, PayloadKind kind)
        {
            string name = SongFolderName.Clean(Path.GetFileName(song.FileName));
            if (name.Length == 0)
            {
                string fromUrl = song.DownloadUrl.Length > 0 ? Uri.UnescapeDataString(song.DownloadUrl.Split('?')[0].Split('/').Last()) : "";
                name = SongFolderName.Clean(fromUrl);
            }
            if (name.Length == 0) name = SongFolderName.Clean(song.FileId);
            if (kind == PayloadKind.Sng && !name.EndsWith(".sng", StringComparison.OrdinalIgnoreCase)) name += ".sng";
            return name;
        }

        private static int Extract(string archivePath, string destination, CancellationToken cancel)
        {
            string root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
            int files = 0;
            using (var archive = ArchiveFactory.OpenArchive(archivePath, new SharpCompress.Readers.ReaderOptions()))
            {
                foreach (var entry in archive.Entries)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (entry.IsDirectory || string.IsNullOrEmpty(entry.Key)) continue;

                    string relative = entry.Key.Replace('\\', '/');
                    if (relative.Split('/').Any(part => part == "__MACOSX" || JunkNames.Contains(part))) continue;

                    // Zip-slip: an entry may not land outside the destination.
                    string path = Path.GetFullPath(Path.Combine(destination, relative.TrimStart('/')));
                    if (!path.StartsWith(root, StringComparison.Ordinal))
                        throw new InstallException($"The archive has an unsafe path ({entry.Key}), so it wasn't installed.");

                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    using (var input = entry.OpenEntryStream())
                    using (var output = File.Create(path))
                        input.CopyTo(output);
                    files++;
                }
            }
            return files;
        }

        /// <summary>Archives often wrap everything in one folder: lift its contents up, so the song isn't two folders deep.</summary>
        private static void Flatten(string folder)
        {
            while (true)
            {
                var dirs = Directory.GetDirectories(folder);
                if (dirs.Length != 1 || Directory.GetFiles(folder).Length != 0) return;
                string inner = dirs[0];
                string temp = folder + "~" + Guid.NewGuid().ToString("N").Substring(0, 6);
                Directory.Move(inner, temp);
                foreach (var dir in Directory.GetDirectories(temp)) Directory.Move(dir, Path.Combine(folder, Path.GetFileName(dir)));
                foreach (var file in Directory.GetFiles(temp)) File.Move(file, Path.Combine(folder, Path.GetFileName(file)));
                Directory.Delete(temp);
            }
        }

        private static void TryDelete(string folder)
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); } catch { /* best effort */ }
        }

        private static void TryDeleteIfEmpty(string folder)
        {
            try { if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder); } catch { }
        }
    }
}
