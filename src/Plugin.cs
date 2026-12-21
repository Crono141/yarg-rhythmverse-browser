using System;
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
    /// and adds the Song Browser page to the main menu (<see cref="MenuEntry"/>).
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

        /// <summary>30-second previews of the selected song from Deezer.</summary>
        internal static ConfigEntry<bool> Previews { get; private set; }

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
            Previews = Config.Bind("Previews", "Enabled", true,
                "Play a 30-second preview of the selected song, from Deezer's public music API. Sends the artist and title " +
                "of the song you stop on to Deezer (once per song; answers are cached).");
            DumpMenus = Config.Bind("Debug", "DumpMenus", false,
                "Write YARG's menu hierarchy to BepInEx/" + HierarchyDump.FileName + " each time the main menu loads.");

            try
            {
                _harmony = new Harmony(MyPluginInfo.PLUGIN_GUID);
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
            AnnounceFinishedVideos();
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

        /// <summary>Toasts for downloads that finished on the queue's worker threads, here on the main thread.</summary>
        private static void AnnounceFinishedDownloads()
        {
            var services = BrowserServices.Existing;
            if (services == null) return;
            while (services.TakeFinished(out var item))
            {
                try
                {
                    string name = $"{item.Song.Artist} - {item.Song.Title}";
                    switch (item.State)
                    {
                        case Downloads.DownloadState.Installed:
                            _ = AnnounceInstalled(item, name);
                            FindVideo(item.Folder, name);
                            break;
                        case Downloads.DownloadState.External:
                            Notify.Info($"{name} is hosted on another site. Choose Open Link to get it in your web browser.");
                            break;
                        case Downloads.DownloadState.Failed:
                            Notify.Error($"Couldn't download {name}: {item.Error}");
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
        /// After a download installs: scan it into the library, then say whether it's playable, and if not, why
        /// (YARG's reason, such as encrypted audio).
        /// </summary>
        private static async System.Threading.Tasks.Task AnnounceInstalled(Downloads.DownloadItem item, string name)
        {
            try
            {
                if (DownloadFolder.AddAutomatically()) Notify.Info("Added the download folder to YARG's song folders.");
                if (!DownloadLibrary.Active)
                {
                    Notify.Success($"Downloaded {name}. Refresh the music library to play it.");
                    return;
                }
                await DownloadLibrary.RescanAsync(DownloadFolder.Current);
                string reason = item.Folder != null ? DownloadLibrary.CantPlayReason(item.Folder) : null;
                if (reason != null) Notify.Warning($"Downloaded {name}, but YARG can't play it: {Downloads.BadSongsFile.Short(reason)}.");
                else if (item.Folder != null && DownloadLibrary.HasSongIn(item.Folder)) Notify.Success($"Downloaded {name}. It's in your music library.");
                else Notify.Warning($"Downloaded {name}, but YARG didn't find a song in it.");
            }
            catch (Exception e)
            {
                Log.LogWarning($"Download notification failed: {e.Message}");
            }
        }

        private static bool _toldAboutChvideo;

        /// <summary>
        /// Hands a downloaded song to chvideo to find its music video, if that's switched on, chvideo is installed and
        /// the song is an unpacked chart without a video. It runs in the background; the result is announced later.
        /// </summary>
        internal static void FindVideo(string folder, string name)
        {
            try
            {
                if (!FindVideos.Value || string.IsNullOrEmpty(folder)) return;
                if (Downloads.SongVideos.FoldersMissingVideo(folder).Count == 0) return;
                var finder = BrowserServices.Instance.Videos;
                if (finder == null)
                {
                    if (!_toldAboutChvideo)
                    {
                        _toldAboutChvideo = true;
                        Notify.Info("Install chvideo to give downloads their music videos (see the Song Browser's README).");
                    }
                    return;
                }
                if (finder.Enqueue(folder, name, BrowserServices.VideoSettings()))
                    Log.LogInfo($"Looking for a music video for {name} with chvideo.");
            }
            catch (Exception e)
            {
                Log.LogWarning($"Couldn't start looking for a music video for {name}: {e.Message}");
            }
        }

        /// <summary>Results from chvideo, which ran on a worker thread, announced here on the main thread.</summary>
        private static void AnnounceFinishedVideos()
        {
            var finder = BrowserServices.Existing?.Videos;
            if (finder == null) return;
            while (finder.TakeFinished(out var result))
            {
                try
                {
                    if (result.Added)
                    {
                        Log.LogInfo($"Added a music video to {result.Name}.");
                        Notify.Success($"Added a music video to {result.Name}.");
                        if (DownloadLibrary.Active) _ = DownloadLibrary.RescanAsync(DownloadFolder.Current);
                    }
                    else
                    {
                        Log.LogInfo($"No music video for {result.Name}: {result.Reason}" +
                                    (result.LogFile != null ? $" (chvideo's output: {result.LogFile})" : ""));
                        Notify.Info($"No music video for {result.Name}: {result.Reason}.");
                    }
                }
                catch (Exception e)
                {
                    Log.LogWarning($"Music video notification failed: {e.Message}");
                }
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
