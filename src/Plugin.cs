using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using YargSongBrowser.Browse;
using YargSongBrowser.Downloads;
using YargSongBrowser.Game;
using YargSongBrowser.Sources;
using YargSongBrowser.UI;

namespace YargSongBrowser
{
    /// <summary>
    /// Entry point. Logs YARG's version, checks every YARG internal the plugin depends on (<see cref="HookTargets"/>),
    /// logs the library's song count once YARG's startup scan has finished (and again whenever a rescan changes it),
    /// and adds the Song Browser page, opened from Quickplay (<see cref="QuickplayHooks"/>; a main-menu entry only as a fallback, <see cref="MenuEntry"/>).
    ///
    /// A failure reading or patching YARG switches that feature off and is logged, never thrown into the game.
    /// </summary>
    [BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    public sealed class Plugin : BaseUnityPlugin
    {
        /// <summary>How often YARG's state is polled.</summary>
        private const float PollInterval = 0.5f;

        /// <summary>
        /// If the loading screen is never seen (it came and went before the first poll, or a YARG update renamed it),
        /// the count is logged anyway once the menu scene has been up this long.
        /// </summary>
        private const float LoadingScreenFallbackSeconds = 30f;

        private float _nextPoll;
        private bool _disabled;

        private bool _versionLogged;
        private bool _hooksChecked;
        private bool _sawLoadingScreen;
        private float _menuSince = -1f;
        private bool _libraryReady;
        private int _lastCount = -1;

        internal static HookChecker.Result Hooks { get; private set; }
        internal static ManualLogSource Log { get; private set; }

        /// <summary>Where downloaded songs go. Set on the Song Browser page; empty means the default.</summary>
        internal static ConfigEntry<string> FolderSetting { get; private set; }
        internal static ConfigEntry<string> AddedSetting { get; private set; }

        /// <summary>Writes YARG's menu hierarchy to BepInEx/song-browser-menu-dump.txt when the main menu loads.</summary>
        internal static ConfigEntry<bool> DumpMenus { get; private set; }

        /// <summary>The Song Browser's last choices, kept between sessions.</summary>
        internal static ConfigEntry<string> BrowseParts { get; private set; }
        internal static ConfigEntry<SongSort> BrowseSort { get; private set; }
        internal static ConfigEntry<bool> BrowseReverse { get; private set; }
        internal static ConfigEntry<bool> HideCons { get; private set; }

        /// <summary>Leave out songs the player's YARG library already has (any chart of them).</summary>
        internal static ConfigEntry<bool> HideInLibrary { get; private set; }

        /// <summary>The store browsed when there's no search text: a source id ("rhythmverse", "encore").</summary>
        internal static ConfigEntry<string> BrowseStore { get; private set; }

        /// <summary>Download a chart's video background with it, where the store has both (Chorus Encore).</summary>
        internal static ConfigEntry<bool> VideoBackgrounds { get; private set; }

        /// <summary>After each download, find the song's music video with chvideo, if it's installed.</summary>
        internal static ConfigEntry<bool> FindVideos { get; private set; }
        internal static ConfigEntry<bool> VideoFanUploads { get; private set; }
        internal static ConfigEntry<int> VideoMinHeight { get; private set; }
        internal static ConfigEntry<string> ChvideoPath { get; private set; }
        internal static ConfigEntry<bool> UpdateVideoTools { get; private set; }
        internal static ConfigEntry<bool> VideoToolsDeclined { get; private set; }

        /// <summary>30-second previews of the selected song from Deezer.</summary>
        internal static ConfigEntry<bool> Previews { get; private set; }

        // Library screen
        internal static ConfigEntry<string> RemovedFolderSetting { get; private set; }

        private Harmony _harmony;

        private void Awake()
        {
            Log = Logger;
            Logger.LogInfo($"{MyPluginInfo.PLUGIN_NAME} {MyPluginInfo.PLUGIN_VERSION} loaded.");

            FolderSetting = Config.Bind("Downloads", "Folder", DownloadFolderRules.DefaultFolder(),
                "Where downloaded songs go. Change it on the Song Browser page. The plugin adds it to YARG's song folders by itself.");
            AddedSetting = Config.Bind("Downloads", "AddedToSongFolders", "",
                "The download folder the plugin last added to YARG's song folders (set by the plugin). It adds each folder " +
                "once, so if you take it out of YARG's song folders it stays out. Empty this to have it added again.");
            VideoBackgrounds = Config.Bind("Downloads", "VideoBackgrounds", true,
                "Download a chart's video background with it, where the store has a copy with and without (Chorus Encore). " +
                "Off takes the much smaller copy without the video.");
            FindVideos = Config.Bind("Videos", "FindForDownloads", true,
                "After a song downloads, look for its music video with chvideo (https://github.com/shrunbr/chvideo, " +
                "installed separately) and add it to the song, synced to the chart. Only for unpacked charts that " +
                "come without a video: a .sng or a Rock Band CON can't take one. Does nothing if chvideo isn't installed.");
            VideoFanUploads = Config.Bind("Videos", "AcceptFanUploads", true,
                "Also accept uploads that don't look official, such as fan re-uploads of old videos. Lyric videos, " +
                "covers, playthroughs and live versions are still turned down, and the audio must match the chart.");
            VideoMinHeight = Config.Bind("Videos", "MinimumHeight", 480,
                "Only use videos available in at least this resolution (480, 720, 1080...). 0 takes any size.");
            ChvideoPath = Config.Bind("Videos", "ChvideoPath", "",
                "The chvideo program, if it isn't found by itself (on the PATH or in ~/.local/bin, where " +
                "'uv tool install chvideo' puts it).");
            UpdateVideoTools = Config.Bind("Videos", "UpdateToolsAutomatically", true,
                "For the music video tools the Song Browser set up itself: update them weekly, and at once when YouTube " +
                "changes break them (a newer yt-dlp fixes that).");
            VideoToolsDeclined = Config.Bind("Videos", "SetupDeclined", false,
                "The player said Not Now to setting up the music video tools: downloads don't ask again (More Options still offers it).");
            BrowseStore = Config.Bind("Browse", "Store", "rhythmverse",
                "The store listed when you browse (no search text): rhythmverse or encore. Searches ask every store.");
            BrowseParts = Config.Bind("Browse", "Parts", BrowseOptions.FullBand,
                "The parts a song must all have charted, comma separated: guitar, bass, drums, vocals, keys, proguitar, probass, prokeys. Empty for any song.");
            BrowseSort = Config.Bind("Browse", "Sort", SongSort.MostDownloaded, "How results are ordered.");
            BrowseReverse = Config.Bind("Browse", "Reverse", false, "Run the sort the other way from its usual direction (Z-A, longest first...).");
            HideCons = Config.Bind("Browse", "HideRockBandCons", false,
                "Leave Rock Band CON files out of the results. Their audio may be encrypted, which YARG can't play.");
            HideInLibrary = Config.Bind("Browse", "HideSongsInLibrary", false,
                "Leave out songs your YARG library already has (matched by artist and title, any chart). Off: they're marked instead.");
            RemovedFolderSetting = Config.Bind("Library", "RemovedSongsFolder", "",
                "Where the Library screen's Remove puts songs, so they leave YARG's library and can be put back. Empty: a " +
                "Removed Songs folder beside the download folder (or YARG Removed Songs in your home folder if YARG scans " +
                "that). It must not be inside one of YARG's song folders.");
            Previews = Config.Bind("Previews", "Enabled", true,
                "Play a 30-second preview of the selected song, from Deezer's public music API. Sends the artist and title " +
                "of the song you stop on to Deezer (once per song; answers are cached).");
            DumpMenus = Config.Bind("Debug", "DumpMenus", false,
                "Write YARG's menu hierarchy to BepInEx/" + HierarchyDump.FileName + " each time the main menu loads.");

            try
            {
                _harmony = new Harmony(MyPluginInfo.PLUGIN_GUID);
                QuickplayHooks.Install(_harmony);
                MenuEntry.Install(_harmony);
                DownloadLibrary.Install(_harmony);
            }
            catch (Exception e)
            {
                Logger.LogError($"Could not add the Song Browser menu entry: {e}");
            }
        }

        private void Update()
        {
            AnnounceFinishedDownloads();
            if (_disabled || Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + PollInterval;

            try
            {
                Poll();
            }
            catch (Exception e)
            {
                // Almost always a YARG update having renamed something YargProbe reads
                // (MissingFieldException, MissingMethodException, TypeLoadException).
                _disabled = true;
                Logger.LogError($"Reading YARG failed, so this YARG version is probably unsupported. The plugin is now idle. {e}");
            }
        }

        /// <summary>
        /// Downloads that the queue's worker threads finished with, here on the main thread: an installed song goes on to
        /// its video and its scan (<see cref="ProcessDownload"/>); a failure or a link is said; every end is noted in the
        /// download history.
        /// </summary>
        private static void AnnounceFinishedDownloads()
        {
            var services = BrowserServices.Existing;
            if (services == null) return;
            while (services.TakeFinished(out var item))
            {
                try
                {
                    services.History.Record(item);
                    string name = $"{item.Song.Artist} - {item.Song.Title}";
                    switch (item.State)
                    {
                        case DownloadState.Installed:
                            _ = ProcessDownload(services.Queue, item, name);
                            break;
                        case DownloadState.External:
                            Notify.Info($"{name} is hosted on another site. Choose Open Link to get it in your web browser.",
                                UI.Library.SongBrowserMenu.OpenDownloads);
                            break;
                        case DownloadState.Failed:
                            Notify.Error($"Couldn't download {name}: {item.Error}", UI.Library.SongBrowserMenu.OpenDownloads);
                            break;
                    }
                }
                catch (Exception e)
                {
                    Log.LogWarning($"Download notification failed: {e.Message}");
                }
            }
        }

        /// <summary>
        /// The steps after a download installs, so the song is only announced once it can be played: its music video
        /// first (Finding Video), when that's on and the song can take one, because chvideo rewrites song.ini and YARG
        /// refuses a song whose files changed after it was scanned; then the scan into the library (Processing); then In
        /// Library, and the toast says whether it plays and whether it got a video.
        /// </summary>
        private static async System.Threading.Tasks.Task ProcessDownload(DownloadQueue queue, DownloadItem item, string name)
        {
            bool videoAdded = false, videoIniChanged = false;
            try
            {
                if (DownloadFolder.AddAutomatically()) Notify.Info("Added the download folder to YARG's song folders.");

                var finder = VideoFinderFor(item.Folder);
                if (finder != null)
                {
                    queue.Advance(item, DownloadState.FindingVideo);
                    Log.LogInfo($"Looking for a music video for {name} with chvideo.");
                    var results = await finder.FindAsync(item.Folder, name, BrowserServices.VideoSettings());
                    videoAdded = results.Any(r => r.Added);
                    videoIniChanged = results.Any(r => r.Added && r.IniChanged);
                    item.VideoNote = VideoNote(results);
                    LogVideoResults(results);
                    RememberVideos(results);
                }

                queue.Advance(item, DownloadState.Scanning);
                if (!DownloadLibrary.Active)
                {
                    queue.Advance(item, DownloadState.InLibrary);
                    Notify.Success($"Downloaded {name}. Refresh the music library to play it.", UI.Library.SongBrowserMenu.OpenDownloads);
                    return;
                }
                // In case YARG listed it meanwhile: a video changed song.ini, or the song was downloaded again over its
                // copy (the same chart has the same hash, so the files changing under YARG's entry must be said).
                if (videoIniChanged || item.Again) DownloadLibrary.MarkChanged(item.Folder);
                await DownloadLibrary.RescanAsync(DownloadFolder.Current);
                queue.Advance(item, DownloadState.InLibrary);

                string reason = item.Folder != null ? DownloadLibrary.CantPlayReason(item.Folder) : null;
                string video = videoAdded ? ", with its music video" : "";
                if (reason != null) Notify.Warning($"Downloaded {name}, but YARG can't play it: {BadSongsFile.Short(reason)}.", UI.Library.SongBrowserMenu.OpenDownloads);
                else if (item.Folder != null && DownloadLibrary.HasSongIn(item.Folder)) Notify.Success($"Downloaded {name}{video}. It's in your music library.", UI.Library.SongBrowserMenu.OpenDownloads);
                else Notify.Warning($"Downloaded {name}, but YARG didn't find a song in it.", UI.Library.SongBrowserMenu.OpenDownloads);
            }
            catch (Exception e)
            {
                Log.LogWarning($"Finishing the download of {name} failed: {e.Message}");
                if (item.State != DownloadState.InLibrary) queue.Advance(item, DownloadState.InLibrary);
            }
        }

        /// <summary>
        /// chvideo, if a video should be looked for in this folder: Find Music Videos on, chvideo installed, and an
        /// unpacked chart or a CON without a video. Offers to set up the video tools when there's no chvideo.
        /// </summary>
        private static VideoFinder VideoFinderFor(string folder)
        {
            if (!FindVideos.Value || string.IsNullOrEmpty(folder) || !SongVideos.MayNeedVideo(folder)) return null;
            var finder = BrowserServices.Instance.Videos;
            if (finder == null) VideoToolsSetup.Offer(fromDownload: true);
            return finder;
        }

        /// <summary>For the Downloads screen: "Video added", or why not (one line for a CON pack's songs).</summary>
        private static string VideoNote(List<VideoResult> results)
        {
            if (results.Count == 0) return null;
            if (results.All(r => r.Added)) return "Video added";
            if (results.Count == 1) return "No video: " + results[0].Reason;
            int added = results.Count(r => r.Added);
            return $"{added} of {results.Count} songs got a video";
        }

        private static void LogVideoResults(IEnumerable<VideoResult> results)
        {
            foreach (var result in results)
            {
                Log.LogInfo(result.Added
                    ? $"Added a music video to {result.Name}."
                    : $"No music video for {result.Name}: {result.Reason}" + (result.LogFile != null ? $" (chvideo's output: {result.LogFile})" : ""));
            }
        }

        /// <summary>Notes the video each song got, so Delete Video can turn it down and Find Different Video skip it.</summary>
        private static void RememberVideos(IEnumerable<VideoResult> results)
        {
            foreach (var result in results.Where(r => r.Added && r.Source != null))
                DownloadLibrary.Choices.SetUsedVideo(result.SongKey, result.Source);
        }

        /// <summary>
        /// Finds music videos for a folder of downloads (Find Videos for All Downloads): in the background, then rescans so
        /// YARG takes the changed files. With <paramref name="quiet"/>, a song that got no video is only logged.
        /// </summary>
        internal static async void FindVideoFor(string folder, string name, bool quiet = false)
        {
            try
            {
                if (string.IsNullOrEmpty(folder)) return;
                var finder = BrowserServices.Instance.Videos;
                if (finder == null)
                {
                    VideoToolsSetup.Offer(fromDownload: quiet);
                    return;
                }
                if (!SongVideos.MayNeedVideo(folder))
                {
                    if (!quiet) Notify.Info($"{name} already has a video, or can't take one.");
                    return;
                }
                if (finder.IsQueued(folder)) return;
                var results = await finder.FindAsync(folder, name, BrowserServices.VideoSettings());
                await AfterVideoSearch(results, folder, quiet);
            }
            catch (Exception e)
            {
                Log.LogWarning($"Looking for a music video for {name} failed: {e.Message}");
            }
        }

        /// <summary>
        /// Finds a music video for one song of the library (the Library screen), leaving out the videos the player turned
        /// down for it. An unpacked chart or one song of a CON. Returns when it's done.
        /// </summary>
        internal static async System.Threading.Tasks.Task FindVideoFor(Manage.LibrarySong song, bool quiet = false)
        {
            try
            {
                var finder = BrowserServices.Instance.Videos;
                if (finder == null)
                {
                    VideoToolsSetup.Offer(fromDownload: quiet);
                    return;
                }
                if (!song.CanTakeVideo)
                {
                    if (!quiet) Notify.Info($"{song.Display} is a .sng file, which can't take a video.");
                    return;
                }
                string folder = song.VideoFolder;
                string con = song.VideoPackage;
                if (song.Kind != Manage.SongKind.Folder && con == null)
                {
                    if (!quiet) Notify.Info($"{song.Display}'s song list (songs.dta) wasn't found, so its audio can't be found either.");
                    return;
                }
                if (finder.IsQueued(folder, con != null ? song.SubName : null)) return;
                var settings = BrowserServices.VideoSettings();
                settings.SkipVideos = DownloadLibrary.Choices.VideoFor(song.Key).Rejected;
                if (!quiet) Notify.Info($"Looking for a music video for {song.Display}.");
                var results = await finder.FindAsync(folder, song.Display, settings, con, song.SubName);
                await AfterVideoSearch(results, folder, quiet);
            }
            catch (Exception e)
            {
                Log.LogWarning($"Looking for a music video for {song.Display} failed: {e.Message}");
            }
        }

        private static async System.Threading.Tasks.Task AfterVideoSearch(List<VideoResult> results, string folder, bool quiet)
        {
            LogVideoResults(results);
            RememberVideos(results);
            var item = BrowserServices.Instance.Queue?.Items.LastOrDefault(i => i.Folder == folder);
            if (item != null) item.VideoNote = VideoNote(results);
            Game.LibraryActions.VideosChanged();
            // chvideo rewrote song.ini: YARG would refuse the song until it's scanned again. A CON isn't changed.
            var changed = results.Where(r => r.Added && r.IniChanged).Select(r => r.ChartFolder ?? r.Folder).Distinct().ToList();
            if (changed.Count > 0)
            {
                foreach (string chart in changed) DownloadLibrary.MarkChanged(chart);
                if (DownloadLibrary.Active) await DownloadLibrary.RescanAsync(DownloadFolder.Current);
            }
            foreach (var result in results)
            {
                if (result.Added) Notify.Success($"Added a music video to {result.Name}.");
                else if (!quiet) Notify.Info($"No music video for {result.Name}: {result.Reason}.");
            }
        }

        private void Poll()
        {
            if (!_versionLogged)
            {
                string version = YargProbe.YargVersion();
                if (version == null) return; // YARG's persistent scene hasn't started yet
                _versionLogged = true;
                Logger.LogInfo($"YARG version: {version}");
            }

            if (!_hooksChecked)
            {
                _hooksChecked = true;
                CheckHooks();
            }

            if (!_libraryReady)
            {
                if (!IsStartupScanDone()) return;
                _libraryReady = true;
                LogLibrary();
                DownloadFolder.AddAutomatically();
                // Songs downloaded since YARG's last full rescan aren't in its cache: scan them in now.
                _ = DownloadLibrary.RescanAsync(DownloadFolder.Current);
                return;
            }

            int count = YargProbe.SongCount();
            if (count != _lastCount)
            {
                Logger.LogInfo($"Library changed: {count} songs (was {_lastCount}).");
                _lastCount = count;
            }
        }

        /// <summary>
        /// The startup scan runs behind YARG's loading screen: it is done once that screen has been up and has gone
        /// while the menu scene is loaded.
        /// </summary>
        private bool IsStartupScanDone()
        {
            bool? loading = YargProbe.LoadingScreenActive();
            if (loading == true)
            {
                _sawLoadingScreen = true;
                return false;
            }

            if (YargProbe.CurrentScene() != "Menu")
            {
                _menuSince = -1f;
                return false;
            }
            if (_menuSince < 0f) _menuSince = Time.unscaledTime;

            if (_sawLoadingScreen) return true;
            if (Time.unscaledTime - _menuSince < LoadingScreenFallbackSeconds) return false;

            Logger.LogWarning("Never saw YARG's loading screen; logging the song count without waiting for it.");
            return true;
        }

        private void LogLibrary()
        {
            int count = YargProbe.SongCount();
            _lastCount = count;
            Logger.LogInfo($"SongContainer.Count: {count} songs in the library.");

            var folders = YargProbe.SongFolders();
            Logger.LogInfo($"YARG data folder: {YargProbe.DataFolder()}");
            Logger.LogInfo(folders.Count == 0
                ? "Song folders: none set in YARG."
                : $"Song folders ({folders.Count}): {string.Join(" | ", folders)}");
        }

        /// <summary>
        /// Logs which YARG internals later phases rely on are present in this YARG build. Only logs for now; later
        /// phases read <see cref="Hooks"/> and switch off any feature with a missing target.
        /// </summary>
        private void CheckHooks()
        {
            try
            {
                Hooks = HookChecker.Check(AppDomain.CurrentDomain.GetAssemblies());
            }
            catch (Exception e)
            {
                Logger.LogWarning($"Hook check failed to run: {e}");
                return;
            }

            if (Hooks.Missing.Count == 0)
            {
                Logger.LogInfo($"Hook check: all {Hooks.Checked} YARG targets found.");
                return;
            }

            Logger.LogWarning($"Hook check: {Hooks.Missing.Count} of {Hooks.Checked} YARG targets missing. " +
                              $"Features that will be off: {string.Join(", ", Hooks.BrokenFeatures.OrderBy(f => f))}.");
            foreach (var (target, problem) in Hooks.Missing)
                Logger.LogWarning($"  [{target.Feature}] {target}: {problem}");
        }
    }
}
