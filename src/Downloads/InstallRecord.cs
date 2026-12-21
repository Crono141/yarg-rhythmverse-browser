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

        // For the Downloads screen's sidebar (1.5.0); older records don't have them.
        [JsonProperty("album", NullValueHandling = NullValueHandling.Ignore)] public string Album;
        [JsonProperty("album_art", NullValueHandling = NullValueHandling.Ignore)] public string AlbumArtUrl;
        [JsonProperty("genre", NullValueHandling = NullValueHandling.Ignore)] public string Genre;
        [JsonProperty("year", NullValueHandling = NullValueHandling.Ignore)] public long? Year;
        [JsonProperty("length", NullValueHandling = NullValueHandling.Ignore)] public long? SongLengthSeconds;
        [JsonProperty("origin", NullValueHandling = NullValueHandling.Ignore)] public string Origin;

        // Where it was downloaded from (1.7.0), so it can be downloaded again; older records don't have them.
        [JsonProperty("download_url", NullValueHandling = NullValueHandling.Ignore)] public string DownloadUrl;
        [JsonProperty("download_page_url", NullValueHandling = NullValueHandling.Ignore)] public string DownloadPageUrl;
        [JsonProperty("no_video_url", NullValueHandling = NullValueHandling.Ignore)] public string NoVideoUrl;
        [JsonProperty("external_url", NullValueHandling = NullValueHandling.Ignore)] public string ExternalUrl;

        /// <summary>A .sng downloaded in its copy with a video inside (Chorus Encore), which the folder doesn't show.</summary>
        [JsonProperty("bundled_video", NullValueHandling = NullValueHandling.Ignore)] public bool? BundledVideo;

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
            Album = song.Album,
            AlbumArtUrl = song.AlbumArtUrl,
            Genre = song.Genre,
            Year = song.Year,
            SongLengthSeconds = song.SongLengthSeconds,
            Origin = song.Origin,
            DownloadUrl = NullIfEmpty(song.DownloadUrl),
            DownloadPageUrl = NullIfEmpty(song.DownloadPageUrl),
            NoVideoUrl = NullIfEmpty(song.NoVideoUrl),
            ExternalUrl = NullIfEmpty(song.ExternalUrl),
        };

        private static string NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;

        /// <summary>The song as far as the record knows it, for showing a download made in an earlier session.</summary>
        public SongFile ToSongFile() => new SongFile
        {
            Source = Source,
            FileId = FileId,
            SongId = SongId,
            Title = Title,
            Artist = Artist,
            Charter = Charter,
            GameFormat = GameFormat,
            IsCon = string.Equals(Payload, nameof(PayloadKind.Con), StringComparison.Ordinal) ? true : (bool?) null,
            FileUpdated = FileUpdated,
            SizeBytes = SizeBytes,
            DetailUrl = DetailUrl,
            GameFileHash = GameFileHash,
            GameplayFileHash = GameplayFileHash,
            Album = Album ?? "",
            AlbumArtUrl = AlbumArtUrl ?? "",
            Genre = Genre ?? "",
            Year = Year,
            SongLengthSeconds = SongLengthSeconds,
            Origin = Origin ?? "",
            DownloadUrl = DownloadUrl ?? "",
            // A Rhythmverse file's download page is known from its id, for records from before the links were kept.
            DownloadPageUrl = DownloadPageUrl ?? (Source == "rhythmverse" && FileId.Length > 0 ? "https://rhythmverse.co/download/" + FileId : ""),
            NoVideoUrl = NoVideoUrl ?? "",
            ExternalUrl = ExternalUrl ?? "",
        };

        /// <summary>Whether <paramref name="song"/> has what its store needs to download it (a link, or a download page).</summary>
        public static bool CanDownload(SongFile song) =>
            song.IsExternal || song.DownloadUrl.Length > 0 || song.DownloadPageUrl.Length > 0;

        /// <summary>When it was downloaded (UTC), if the record says.</summary>
        public DateTime? DownloadedAtUtc =>
            DateTime.TryParse(DownloadedAt, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var at)
                ? at
                : (DateTime?) null;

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
