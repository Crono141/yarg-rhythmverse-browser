using System;
using System.Linq;
using BepInEx;
using UnityEngine;
using YargRhythmverseBrowser.Game;

namespace YargRhythmverseBrowser
{
    /// <summary>
    /// Entry point. Phase 0 only proves the plugin loads into YARG and can read it: it logs YARG's version, checks
    /// every YARG internal later phases depend on (<see cref="HookTargets"/>), and logs the library's song count once
    /// YARG's startup scan has finished, then again whenever a rescan changes it.
    ///
    /// Nothing here patches YARG. A failure reading YARG switches that reading off and is logged, never thrown into
    /// the game.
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

        private void Awake()
        {
            Logger.LogInfo($"{MyPluginInfo.PLUGIN_NAME} {MyPluginInfo.PLUGIN_VERSION} loaded.");
        }

        private void Update()
        {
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
