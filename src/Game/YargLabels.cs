using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using YARG.Localization;

namespace YargSongBrowser.Game
{
    /// <summary>
    /// The plugin's own help-bar labels ("Retry", "Find Video"). YARG's help bar shows a label by translation key and,
    /// for a key it doesn't know, shows the key and logs a warning each time; so the plugin adds its few English labels to
    /// YARG's translation table (LocalizationManager._localizationMap) under "SongBrowser.*". If that table can't be
    /// reached, the label falls back to one of YARG's own keys.
    /// </summary>
    internal static class YargLabels
    {
        private static Dictionary<string, string> _map;
        private static bool _looked;

        public static string Key(string text, string fallbackKey)
        {
            string key = "SongBrowser." + new string(text.Where(char.IsLetterOrDigit).ToArray());
            try
            {
                var map = Map();
                if (map == null) return fallbackKey;
                lock (map) map[key] = text; // again each time: a language change reloads the table
                return key;
            }
            catch (Exception)
            {
                return fallbackKey;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Dictionary<string, string> Map()
        {
            if (_looked) return _map;
            _looked = true;
            if (Plugin.Hooks != null && !Plugin.Hooks.IsFeatureAvailable(HookTargets.Labels)) return null;
            _map = AccessTools.Field(typeof(LocalizationManager), "_localizationMap")?.GetValue(null) as Dictionary<string, string>;
            return _map;
        }
    }
}
