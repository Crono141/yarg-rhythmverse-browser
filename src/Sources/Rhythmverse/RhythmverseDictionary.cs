using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Sources.Rhythmverse
{
    /// <summary>
    /// The dictionary endpoint (<c>/api/yarg/dictionary/list</c>): display labels for the codes the list and search
    /// endpoints use in filters. Shape as seen on 2026-12-19 (<c>tests/fixtures/dictionary.real.json</c>):
    /// <c>data.filters.&lt;key&gt;</c> maps codes to labels (genre, rating, instruments_list, song_length, difficulties,
    /// vocals, audio, gender, vocal_parts), <c>data.filters.gameformats.&lt;format&gt;</c> describes each game format
    /// (YARG's lists its instruments), and <c>data.game_specific.difficulties</c> names Easy to Expert.
    /// </summary>
    public sealed class RhythmverseDictionary
    {
        /// <summary>The whole <c>data</c> object, for anything not typed here.</summary>
        public readonly JObject Raw;

        public RhythmverseDictionary(JObject data)
        {
            Raw = data ?? new JObject();
        }

        private JObject Filters => Raw["filters"] as JObject ?? new JObject();

        /// <summary>
        /// Code → label for one filter, e.g. <c>Labels("genre")["metal"] == "Metal"</c>. Empty if the key is unknown
        /// or its value isn't a plain code-to-label map. Labels that aren't text (the decade filter's numbers) are
        /// turned into text.
        /// </summary>
        public IReadOnlyDictionary<string, string> Labels(string filterKey)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            if (Filters[filterKey] is JObject map)
            {
                foreach (var property in map.Properties())
                {
                    if (property.Value is JValue value && value.Value != null)
                        result[property.Name] = Convert.ToString(value.Value, System.Globalization.CultureInfo.InvariantCulture);
                }
            }
            return result;
        }

        /// <summary>Instrument code → name (drums → Drums, guitar_coop → Guitar Co-Op, ...).</summary>
        public IReadOnlyDictionary<string, string> Instruments => Labels("instruments_list");

        /// <summary>The instrument codes Rhythmverse lists for YARG, in its order.</summary>
        public IReadOnlyList<string> YargInstruments =>
            (Filters["gameformats"]?["yarg"]?["instruments"] as JArray)?.Select(t => (string) t).Where(s => !string.IsNullOrEmpty(s)).ToList()
            ?? new List<string>();

        /// <summary>Game format code → game name (rb3xbox → Rock Band 3 (Xbox 360), ch → Clone Hero, ...).</summary>
        public IReadOnlyDictionary<string, string> GameFormats
        {
            get
            {
                var result = new Dictionary<string, string>(StringComparer.Ordinal);
                if (Filters["gameformats"] is JObject formats)
                    foreach (var property in formats.Properties())
                        result[property.Name] = (string) property.Value["game"] ?? property.Name;
                return result;
            }
        }
    }
}
