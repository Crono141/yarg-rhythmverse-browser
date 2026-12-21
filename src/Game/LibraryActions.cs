using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using YargSongBrowser.Downloads;
using YargSongBrowser.Manage;
using YargSongBrowser.UI;

namespace YargSongBrowser.Game
{
    /// <summary>
    /// What the Library screen does to songs (1.6.0, Crono141, 2026-12-21): hide and unhide, remove to the Removed Songs
    /// folder and back, delete a video or find a different one, and move downloads when the download folder changes.
    /// File work runs on the thread pool; YARG's library is re-sorted on the main thread afterwards, so the music
    /// library shows the change without a rescan. Each says what happened in a toast.
    /// </summary>
    internal static class LibraryActions
    {
        private static LibraryChoices Choices => DownloadLibrary.Choices;

        /// <summary>Bumped when a song's video may have changed, so the Library screen looks again.</summary>
        public static int VideoEpoch { get; private set; }

        /// <summary>Bumped when files moved (removed, restored, downloads moved), so the Library screen reads them again.</summary>
        public static int FilesEpoch { get; private set; }

        public static void VideosChanged() => VideoEpoch++;

        private static bool _busy;

        // ------------------------------------------------------------ hiding

        public static void Hide(LibrarySong song)
        {
            Choices.Hide(song, DateTime.UtcNow);
            DownloadLibrary.Resort();
            Notify.Info($"{song.Display} is hidden from your music library. It's on the Library screen's Hidden list.");
        }

        public static void Unhide(HiddenSong hidden)
        {
            Choices.Unhide(hidden.Hash);
            DownloadLibrary.Resort();
            Notify.Success($"{Display(hidden.Artist, hidden.Title)} is back in your music library.");
        }

        // ------------------------------------------------------------ removing

        /// <summary>Where removed songs go now; null (and the player told why) if there's nowhere YARG doesn't scan.</summary>
        public static string RemovedFolder()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var scanned = YargProbe.SongFolders().ToList();
            try
            {
                string setlists = YARG.Helpers.PathHelper.SetlistPath;
                if (!string.IsNullOrEmpty(setlists)) scanned.Add(setlists);
            }
            catch (Exception)
            {
                // Without the setlist folder: the others still count.
            }
            return LibraryFiles.RemovedFolder(Plugin.RemovedFolderSetting.Value, DownloadFolder.Current, home, scanned);
        }

        /// <summary>
        /// Moves a song (a CON: the whole pack, <paramref name="pack"/> its songs) to the Removed Songs folder and takes it
        /// out of YARG's library.
        /// </summary>
        public static async Task Remove(LibrarySong song, IReadOnlyList<LibrarySong> pack)
        {
            if (!Start()) return;
            try
            {
                string folder = RemovedFolder();
                if (folder == null)
                {
                    Notify.Error("There's nowhere to put removed songs that YARG doesn't scan. Set [Library] RemovedSongsFolder in the plugin's settings.");
                    return;
                }
                var removed = await Task.Run(() => LibraryFiles.Remove(song, pack, folder, DateTime.UtcNow));
                Choices.AddRemoved(removed);
                FilesChanged();
                Notify.Success($"Removed {removed.Display}. It's in {folder}, and on the Library screen's Removed list to put back.");
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Notify.Error($"Couldn't remove {song.Display}: {e.Message}.");
            }
            finally
            {
                _busy = false;
            }
        }

        public static async Task Restore(RemovedSong removed)
        {
            if (!Start()) return;
            try
            {
                await Task.Run(() => LibraryFiles.Restore(removed));
                Choices.ForgetRemoved(removed.Id);
                FilesChanged();
                // Its files are back with their times unchanged, so YARG's entry for it plays again; a song YARG never had
                // (its rescan ran while it was away) is in the download folder's scan, or needs a library refresh.
                if (DownloadFolderRules.IsSameOrInside(removed.OriginalPath, DownloadFolder.Current))
                    await DownloadLibrary.RescanAsync(DownloadFolder.Current);
                Notify.Success($"Put {removed.Display} back in your music library.");
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Notify.Error($"Couldn't put {removed.Display} back: {e.Message}.");
            }
            finally
            {
                _busy = false;
            }
        }

        public static async Task DeleteForGood(IReadOnlyList<RemovedSong> songs)
        {
            if (songs.Count == 0 || !Start()) return;
            int deleted = 0;
            try
            {
                foreach (var removed in songs)
                {
                    try
                    {
                        await Task.Run(() => LibraryFiles.DeleteForGood(removed));
                        Choices.ForgetRemoved(removed.Id);
                        deleted++;
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                    {
                        Notify.Error($"Couldn't delete {removed.Display}: {e.Message}.");
                    }
                }
                FilesEpoch++;
                if (deleted > 0) Notify.Success(songs.Count == 1 ? $"Deleted {songs[0].Display} for good." : $"Deleted {deleted} removed songs for good.");
            }
            finally
            {
                _busy = false;
            }
        }

        // ------------------------------------------------------------ videos

        /// <summary>
        /// Deletes the song's video, turns that video down for the song (so Find Different Video skips it) and, for an
        /// unpacked chart, has the song scanned again: its song.ini changed back.
        /// </summary>
        public static async Task<bool> DeleteVideo(LibrarySong song, bool quiet = false)
        {
            LibraryFiles.VideoDeletion result;
            try
            {
                result = await Task.Run(() => LibraryFiles.DeleteVideo(song));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Notify.Error($"Couldn't delete the video of {song.Display}: {e.Message}.");
                return false;
            }
            if (result.Error != null)
            {
                Notify.Info($"Can't delete the video of {song.Display}: {result.Error}.");
                return false;
            }
            Choices.RejectUsedVideo(song.Key);
            VideosChanged();
            if (song.Kind == SongKind.Folder)
            {
                DownloadLibrary.MarkChanged(song.Location);
                if (DownloadLibrary.Active) await DownloadLibrary.RescanAsync(DownloadFolder.Current);
            }
            if (!quiet) Notify.Success($"Deleted the video of {song.Display}.");
            return true;
        }

        /// <summary>
        /// Deletes the song's video and looks for another, leaving out every video turned down for it. Needs a chvideo that
        /// can skip videos (Crono141's, for now); without one it would most likely pick the same video again.
        /// </summary>
        public static async void FindDifferentVideo(LibrarySong song)
        {
            try
            {
                var finder = BrowserServices.Instance.Videos;
                if (finder == null)
                {
                    VideoToolsSetup.Offer(fromDownload: false);
                    return;
                }
                bool canSkip = await Task.Run(() => finder.CanSkip);
                if (!canSkip)
                {
                    // Asked there and then: the Song Browser's own tools have a chvideo that can.
                    UI.Library.SongBrowserMenu.AskVideoSetup(
                        $"Your chvideo can't leave a video out, so it would pick the same one. Set Up installs the Song Browser's own video tools ({VideoTools.SizeText}, once), which can.");
                    return;
                }
                var known = Choices.VideoFor(song.Key);
                if (song.HasVideo() == true && !await DeleteVideo(song, quiet: true)) return;
                if (known.Used.Length == 0)
                    Notify.Info($"Which video {song.Display} had wasn't recorded, so chvideo may find the same one. If so, delete it and try again.");
                await Plugin.FindVideoFor(song);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Finding a different video for {song.Display} failed: {e.Message}");
            }
        }

        // ------------------------------------------------------------ the download folder

        /// <summary>
        /// Moves every download from the old download folder into the new one (already set up as the download folder),
        /// then takes the old folder out of YARG's song folders if nothing else is left in it.
        /// </summary>
        public static async Task MoveDownloads(string from, string to)
        {
            if (!Start()) return;
            try
            {
                int total = LibraryFiles.DownloadsIn(from).Count;
                Notify.Info($"Moving {total} downloads to {to}...");
                var result = await Task.Run(() => LibraryFiles.MoveDownloads(from, to));
                Choices.Relocate(from, to);
                if (result.Moved > 0) Choices.AddMovedAway(from, DateTime.UtcNow);

                string dropped = "";
                if (!result.OldFolderHasSongs && DownloadFolder.RemoveFromYargSongFolders(from)) dropped = " The old folder is no longer one of YARG's song folders.";
                else if (result.Skipped.Count > 0 || result.Failed.Count > 0) Choices.AddEarlierDownloadFolder(from);

                await BrowserServices.Instance.OpenFolderAsync(to);
                await DownloadLibrary.RescanAsync(to);
                FilesChanged();

                string message = $"Moved {result.Moved} downloads to {to}.{dropped}";
                if (result.Skipped.Count > 0) message += $" {result.Skipped.Count} stayed, because the new folder has one of the same name.";
                if (result.Failed.Count > 0)
                {
                    message += $" {result.Failed.Count} couldn't be moved (details in the BepInEx log).";
                    foreach (string failure in result.Failed) Plugin.Log.LogWarning("Not moved: " + failure);
                }
                if (result.Failed.Count > 0 || result.Skipped.Count > 0) Notify.Warning(message);
                else Notify.Success(message);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Notify.Error($"Moving the downloads failed: {e.Message}.");
            }
            finally
            {
                _busy = false;
            }
        }

        // ------------------------------------------------------------ helpers

        private static bool Start()
        {
            if (_busy)
            {
                Notify.Info("Wait a moment: the last change is still being made.");
                return false;
            }
            _busy = true;
            return true;
        }

        private static void FilesChanged()
        {
            FilesEpoch++;
            VideosChanged();
            BrowserServices.Instance.Index?.Refresh();
            DownloadLibrary.Resort();
        }

        private static string Display(string artist, string title) => string.IsNullOrEmpty(artist) ? title : artist + " - " + title;
    }
}
