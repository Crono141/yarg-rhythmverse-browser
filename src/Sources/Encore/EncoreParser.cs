using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace YargSongBrowser.Sources.Encore
{
    /// <summary>
    /// Reads Chorus Encore's search answers (<c>POST api.enchor.us/v1/search</c>) into <see cref="SongFile"/>s. Field
    /// names and the file URLs were read from the site's own web app on 2026-12-20 (docs/ENCORE.md); saved answers are
    /// in tests/fixtures/encore-*.real.json.
    /// </summary>
    public static class EncoreParser
    {
        public const string SiteUrl = "https://www.enchor.us";
        public const string FilesUrl = "https://files.enchor.us";

        /// <summary>Encore always answers 10 charts per page.</summary>
        public const int PageSize = 10;

        /// <summary>
        /// The parts the browser filters on, as Encore names their difficulty fields (<c>diff_guitar</c>...). Encore's
        /// <c>diff_drums_real</c> is pro drums; it has no pro guitar, bass or keys.
        /// </summary>
        private static readonly Dictionary<string, string> DifficultyNames = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["diff_guitar"] = "guitar",
            ["diff_bass"] = "bass",
            ["diff_drums"] = "drums",
            ["diff_drums_real"] = "prodrums",
            ["diff_keys"] = "keys",
            ["diff_vocals"] = "vocals",
            ["diff_rhythm"] = "rhythm",
            ["diff_guitar_coop"] = "guitar_coop",
            ["diff_guitarghl"] = "guitarghl",
            ["diff_bassghl"] = "bassghl",
            ["diff_band"] = "band",
        };

        public static SongPage ParseSongPage(string json, int page)
        {
            JObject root;
            try
            {
                root = JsonConvert.DeserializeObject<JObject>(json, new JsonSerializerSettings { DateParseHandling = DateParseHandling.None });
            }
            catch (JsonException e)
            {
                throw new SourceException("Chorus Encore sent something that isn't search results.", e);
            }
            if (root == null || !(root["data"] is JArray data))
                throw new SourceException("Chorus Encore sent something that isn't search results.");

            var result = new SongPage
            {
                Page = (int?) root["page"] ?? page,
                Records = PageSize,
                TotalFiltered = (long?) root["found"] ?? 0,
                TotalAvailable = (long?) root["out_of"] ?? 0,
                Returned = data.Count,
            };
            foreach (var item in data.OfType<JObject>())
            {
                var song = ParseChart(item);
                if (song != null) result.Songs.Add(song);
            }
            return result;
        }

        public static SongFile ParseChart(JObject chart)
        {
            string md5 = Text(chart["md5"]);
            if (md5.Length != 32) return null; // no file to download

            int encoder = (int?) chart["encoderVersion"] ?? 0;
            bool video = (bool?) chart["hasVideoBackground"] ?? false;
            var song = new SongFile
            {
                Source = EncoreSource.SourceId,
                FileId = md5.ToLowerInvariant(),
                SongId = (long?) chart["songId"],
                Title = Text(chart["name"]),
                Artist = Text(chart["artist"]),
                Album = Text(chart["album"]),
                Genre = Text(chart["genre"]),
                Charter = Text(chart["charter"]),
                Origin = Text(chart["icon"]),
                GameFormat = "sng",
                IsCon = false,
                HasVideo = video,
                Uploader = Text(chart["applicationUsername"]),
                FileUpdated = Timestamp(Text(chart["modifiedTime"])),
                GameFileHash = Text(chart["chartHash"]),
                DownloadUrl = FileUrl(md5, encoder, false),
                NoVideoUrl = video ? FileUrl(md5, encoder, true) : "",
            };
            song.Uploaded = song.FileUpdated;
            // The name Encore's own site gives the file: "Artist - Song (Charter).sng".
            song.FileName = $"{Or(song.Artist, "Unknown Artist")} - {Or(song.Title, "Unknown Name")} ({Or(song.Charter, "Unknown Charter")}).sng";
            if (long.TryParse(Text(chart["year"]), NumberStyles.Integer, CultureInfo.InvariantCulture, out long year) && year > 0)
                song.Year = year;
            long? length = (long?) chart["song_length"];
            if (length > 0) song.SongLengthSeconds = length.Value / 1000;
            string art = Text(chart["albumArtMd5"]);
            if (art.Length == 32) song.AlbumArtUrl = $"{FilesUrl}/{art}.jpg";
            string pack = Text(chart["packName"]);
            if (pack.Length > 0) song.GameSource = pack;

            foreach (var pair in DifficultyNames)
            {
                int? value = (int?) chart[pair.Key];
                if (value.HasValue) song.Difficulties[pair.Value] = value.Value;
            }
            // Vocals and some parts can be charted without a difficulty; the chart's own note data says which.
            var notes = chart["notesData"] as JObject;
            if (notes != null)
            {
                foreach (var instrument in (notes["instruments"] as JArray ?? new JArray()).Select(Text))
                    if (song.Difficulty(instrument) is null or < 0) song.Difficulties[instrument] = 0;
                if ((bool?) notes["hasVocals"] == true && song.Difficulty("vocals") is null or < 0) song.Difficulties["vocals"] = 0;
            }
            return song;
        }

        /// <summary>
        /// A chart's .sng file: <c>&lt;md5&gt;.sng</c> for the first encoder version, <c>charts/v&lt;n&gt;/&lt;md5&gt;.sng</c>
        /// after it; charts with a video background also have a <c>_novideo</c> copy.
        /// </summary>
        public static string FileUrl(string md5, int encoderVersion, bool noVideo) =>
            $"{FilesUrl}/{(encoderVersion > 0 ? $"charts/v{encoderVersion}/" : "")}{md5}{(noVideo ? "_novideo" : "")}.sng";

        /// <summary>Encore's ISO time as the other sources write it (<c>2026-12-01 18:22:05</c>), so dates sort and group alike.</summary>
        public static string Timestamp(string iso)
        {
            if (DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var time))
                return time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            return iso ?? "";
        }

        private static string Or(string text, string fallback) => text.Length > 0 ? text : fallback;

        private static string Text(JToken token) => token == null || token.Type == JTokenType.Null ? "" : ((string) token ?? "").Trim();
    }
}
