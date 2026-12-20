using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Downloads
{
    /// <summary>
    /// <c>song-browser.json</c>, written next to every installed song: where it came from, what was downloaded and when,
    /// for "In library" badges, skipping duplicates, update detection (file_updated), and crediting the charter.
    /// </summary>
    public sealed class InstallRecord
    {
        public const string FileName = "song-browser.json";

        /// <summary>The <see cref="ISongSource.Id"/> it was downloaded from, e.g. "rhythmverse".</summary>
        [JsonProperty("source")] public string Source = "";
        [JsonProperty("file_id")] public string FileId = "";
        [JsonProperty("song_id")] public long? SongId;
        [JsonProperty("artist")] public string Artist = "";
        [JsonProperty("title")] public string Title = "";
        [JsonProperty("charter")] public string Charter = "";
        [JsonProperty("gameformat")] public string GameFormat = "";
        [JsonProperty("payload")] public string Payload = "";
        [JsonProperty("gamefile_hash")] public string GameFileHash = "";
        [JsonProperty("gameplay_file_hash")] public string GameplayFileHash = "";
        [JsonProperty("file_updated")] public string FileUpdated = "";
        [JsonProperty("size")] public long? SizeBytes;
        [JsonProperty("page")] public string DetailUrl = "";
        [JsonProperty("downloaded_at")] public string DownloadedAt = "";

        /// <summary>
        /// True when a CON download was converted into YARG's extracted layout by the colocated
        /// RbCon2Yarg library (external processing - docs/LIBRARY.md). Absent for anything that
        /// was stored as it came.
        /// </summary>
        [JsonProperty("converted", NullValueHandling = NullValueHandling.Ignore)]
        public bool? Converted;

        /// <summary>Soft failures from that conversion (original bytes were kept for those songs).</summary>
        [JsonProperty("conversion_warnings", NullValueHandling = NullValueHandling.Ignore)]
        public List<string> ConversionWarnings;

        public string Key => Source + ":" + FileId;

        public static InstallRecord For(SongFile song, PayloadKind payload, DateTime now) => new InstallRecord
        {
            Source = song.Source,
            FileId = song.FileId,
            SongId = song.SongId,
            Artist = song.Artist,
            Title = song.Title,
            Charter = song.Charter,
            GameFormat = song.GameFormat,
            Payload = payload.ToString(),
            GameFileHash = song.GameFileHash,
            GameplayFileHash = song.GameplayFileHash,
            FileUpdated = song.FileUpdated,
            SizeBytes = song.SizeBytes,
            DetailUrl = song.DetailUrl,
            DownloadedAt = now.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
        };

        public void Write(string folder) =>
            File.WriteAllText(Path.Combine(folder, FileName), JsonConvert.SerializeObject(this, Formatting.Indented));

        /// <summary>Null if the folder has no readable record.</summary>
        public static InstallRecord Read(string folder)
        {
            try
            {
                string path = Path.Combine(folder, FileName);
                return File.Exists(path) ? JsonConvert.DeserializeObject<InstallRecord>(File.ReadAllText(path)) : null;
            }
            catch (Exception e) when (e is IOException || e is JsonException || e is UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
