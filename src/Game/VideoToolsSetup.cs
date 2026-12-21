using System;
using System.Threading.Tasks;
using YargSongBrowser.Downloads;
using YargSongBrowser.UI;

namespace YargSongBrowser.Game
{
    /// <summary>
    /// Setting up the music video tools in game (<see cref="VideoTools"/>), only once the player says yes: the question
    /// comes when videos are first wanted and no chvideo is found (Crono141, 2026-12-21). Asked in the page's popup when
    /// the player pressed something; from a download in the background, a toast to click instead.
    /// </summary>
    internal static class VideoToolsSetup
    {
        public static bool Running { get; private set; }

        private static bool _offeredThisSession;

        private static VideoTools Tools => BrowserServices.Instance.Tools;

        /// <summary>The popup's header: one short line.</summary>
        public const string Header = "Set Up Music Videos?";

        /// <summary>What it means, in the toast shown with the popup.</summary>
        public static string Question =>
            $"Music videos need chvideo, Python and FFmpeg: Set Up downloads them once ({VideoTools.SizeText}) into the plugin's own folder.";

        /// <summary>
        /// No chvideo was found when videos were wanted. <paramref name="fromDownload"/>: a download finished, nobody
        /// asked; offer once a session with a toast, and never after Not Now.
        /// </summary>
        public static void Offer(bool fromDownload)
        {
            if (Running)
            {
                if (!fromDownload) Notify.Info("The music video tools are still being set up.");
                return;
            }
            if (!VideoTools.Supported(System.Runtime.InteropServices.RuntimeInformation.OSArchitecture))
            {
                if (!fromDownload) Notify.Info("Music videos need a 64-bit computer.");
                return;
            }
            if (fromDownload)
            {
                if (_offeredThisSession || Plugin.VideoToolsDeclined.Value) return;
                _offeredThisSession = true;
                Notify.Info("Downloads can get their music videos. Click to set that up.", () => UI.Library.SongBrowserMenu.AskVideoSetup());
                return;
            }
            UI.Library.SongBrowserMenu.AskVideoSetup();
        }

        /// <summary>The player said Set Up.</summary>
        public static async void Start()
        {
            if (Running) return;
            Running = true;
            Plugin.VideoToolsDeclined.Value = false;
            try
            {
                Notify.Info("Setting up music videos. This takes a few minutes; you can keep playing.");
                var progress = new Progress<string>(step => Plugin.Log.LogInfo("Music video setup: " + step));
                var outcome = await Task.Run(() => Tools.SetupAsync(progress));
                BrowserServices.Instance.VideoToolsChanged();
                if (outcome.Ok)
                {
                    Plugin.FindVideos.Value = true;
                    Notify.Success("Music videos are set up. Downloads get their videos, and the Library screen can find them.");
                }
                else
                {
                    Notify.Error($"Setting up music videos failed: {outcome.Error}. Details are in the BepInEx log.");
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Setting up music videos failed: {e}");
                Notify.Error("Setting up music videos failed. Details are in the BepInEx log.");
            }
            finally
            {
                Running = false;
            }
        }

        public static void Decline()
        {
            Plugin.VideoToolsDeclined.Value = true;
            Notify.Info("No music videos for now. More Options has Set Up whenever you want them.");
        }

        /// <summary>Update Music Video Tools: reinstall chvideo with the newest yt-dlp.</summary>
        public static async void Update()
        {
            if (Running) return;
            Running = true;
            try
            {
                Notify.Info("Updating the music video tools...");
                string error = await Task.Run(() => Tools.Update());
                BrowserServices.Instance.VideoToolsChanged();
                if (error == null) Notify.Success("The music video tools are up to date.");
                else Notify.Error($"Updating the music video tools failed: {error}.");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Updating the music video tools failed: {e}");
                Notify.Error("Updating the music video tools failed. Details are in the BepInEx log.");
            }
            finally
            {
                Running = false;
            }
        }
    }
}
