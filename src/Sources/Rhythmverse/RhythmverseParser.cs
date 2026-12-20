// Parsing approach (lenient envelope, per-field coercion, which fields to read from the song vs the file) adapted from
// YARGLE's src-tauri/src/rhythmverse.rs, https://github.com/djrobson5/YARGLE, MIT, Copyright (c) 2026 djrobson5.
// See THIRD_PARTY_NOTICES.md.

using System;
using System.Linq;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Sources.Rhythmverse
{
    /// <summary>
    /// Turns Rhythmverse's JSON into <see cref="SongPage"/>. The API fronts about 190,000 records scraped from many
    /// places: fields are often missing, numbers arrive as strings and strings as numbers, and "no results" is
    /// <c>songs: false</c> rather than an empty list. So every field is read and coerced on its own, and a bad row is
    /// skipped rather than failing the page. No network here, so it's tested against saved responses.
    /// </summary>
    public static class RhythmverseParser
    {
        public const string BaseUrl = "https://rhythmverse.co";

        /// <summary>Parses a list or search response. Throws <see cref="SourceException"/> for anything else.</summary>
        public static SongPage ParseSongPage(string json, int page, int records)
        {
            var data = Envelope(json);
            var result = new SongPage { Page = page, Records = records };

            if (data != null)
            {
                var counts = data["records"] as JObject;
                result.TotalAvailable = Long(counts, "total_available") ?? 0;
                result.TotalFiltered = Long(counts, "total_filtered") ?? 0;
                result.Returned = Long(counts, "returned") ?? 0;

                if (data["songs"] is JArray songs)
                {
                    foreach (var item in songs)
                    {
                        var song = MapSong(item as JObject);
                        if (song != null) result.Songs.Add(song);
                    }
                }
            }
            return result;
        }

        /// <summary>The <c>data</c> object of any response, as is.</summary>
        public static JObject ParseData(string json) => Envelope(json) ?? new JObject();

        /// <summary>The dictionary endpoint's labels for filter codes, difficulties and YARG's instruments.</summary>
        public static RhythmverseDictionary ParseDictionary(string json) => new RhythmverseDictionary(ParseData(json));

        /// <summary>Checks <c>{ status: "success", data }</c> and returns <c>data</c> (null when absent).</summary>
        private static JObject Envelope(string json)
        {
            string trimmed = (json ?? "").TrimStart();
            if (trimmed.Length == 0) throw new SourceException("Rhythmverse sent an empty response.");
            if (trimmed[0] == '<')
                throw new SourceException("Rhythmverse sent a web page instead of data (it may be down, or have changed).");

            JObject root;
            try
            {
                root = JObject.Parse(json);
            }
            catch (JsonException e)
            {
                throw new SourceException("Rhythmverse sent data this version can't read.", e);
            }

            string status = Str(root, "status");
            if (!string.Equals(status, "success", StringComparison.OrdinalIgnoreCase))
            {
                string message = Str(root["error"] as JObject, "message");
                if (message.Length == 0) message = Str(root, "message");
                throw new SourceException(message.Length > 0 ? $"Rhythmverse: {message}" : "Rhythmverse returned an error.");
            }

            return root["data"] as JObject;
        }

        private static SongFile MapSong(JObject row)
        {
            if (row == null) return null;
            // Some files have no song data at all (null title and artist); the site lists them first when sorting by
            // title. Nothing useful can be shown for them, so they're left out.
            var d = row["data"] as JObject;
            if (d == null || !d.HasValues) return null;
            var f = row["file"] as JObject ?? new JObject();

            // A row is only useful if it carries a file id to download.
            string fileId = Str(f, "file_id");
            if (fileId.Length == 0) return null;

            string format = Str(f, "gameformat");
            var song = new SongFile
            {
                Source = RhythmverseSource.SourceId,
                FileId = fileId,
                SongId = Long(d, "song_id"),
                // The song's fields, falling back to the file's own copy (file_title, ...) when the song lacks them.
                // Some names arrive HTML-encoded ("&quot;40&quot;"); shown text is decoded.
                Title = Html(FirstNonEmpty(Str(d, "title"), Str(f, "file_title"))),
                Artist = Html(FirstNonEmpty(Str(d, "artist"), Str(f, "file_artist"))),
                Album = Html(FirstNonEmpty(Str(d, "album"), Str(f, "file_album"))),
                Genre = Html(FirstNonEmpty(Str(d, "genre"), Str(f, "file_genre"))),
                Subgenre = Html(FirstNonEmpty(Str(d, "subgenre"), Str(f, "file_subgenre"))),
                Year = Long(d, "year") ?? Long(f, "file_year"),
                SongLengthSeconds = Long(d, "song_length") ?? Long(f, "song_length") ?? Long(f, "file_song_length"),
                AlbumArtUrl = Absolutize(FirstNonEmpty(Str(d, "album_art"), Str(f, "album_art"))),
                Charter = Html(FirstNonEmpty(Str(f, "charter"), Name(f["author"]))),
                GameFormat = format,
                // Rock Band formats are CONs (rb3xbox, and the other rb*/tbrb* consoles); Clone Hero (ch) and rv aren't.
                IsCon = format.Length == 0 ? (bool?) null : format.StartsWith("rb", StringComparison.Ordinal) || format.StartsWith("tbrb", StringComparison.Ordinal),
                GameSource = Str(f, "gamesource"),
                Origin = Str(f, "source"),
                Rating = Str(d, "rating").ToLowerInvariant(),
                SizeBytes = Long(f, "size"),
                Downloads = Long(f, "downloads") ?? Long(d, "downloads"),
                Thanks = Long(f, "thanks"),
                AllDifficulties = AllDifficulties(f),
                AudioType = Str(f, "audio_type").ToLowerInvariant(),
                OtherCharts = Long(d, "versions_all"),
                Uploader = FirstNonEmpty(Name(f["user"]), Name(f["author"])),
                // record_updated is usually 0000-00-00; upload_date is the real one.
                Uploaded = Dated(Str(f, "upload_date")) ?? Dated(Str(f, "release_date")) ?? Str(f, "record_created"),
                FileUpdated = Dated(Str(f, "file_updated")) ?? "",
                FileName = FirstNonEmpty(Str(f, "file_name"), Str(f, "filename")),
                GameFileHash = Str(f, "gamefile_hash"),
                GameplayFileHash = Str(f, "gameplay_file_hash"),
                // file_url is the song file's page (/songfile/<id>); download_page_url is its download page.
                DetailUrl = FirstNonEmpty(Absolutize(FirstNonEmpty(Str(f, "file_url_full"), Str(f, "file_url"))), $"{BaseUrl}/songfile/{fileId}"),
                DownloadPageUrl = FirstNonEmpty(Absolutize(FirstNonEmpty(Str(f, "download_page_url_full"), Str(f, "download_page_url"))), $"{BaseUrl}/download/{fileId}"),
                DownloadUrl = Absolutize(Str(f, "download_url")),
                ExternalUrl = WebUrl(Str(f, "external_url")),
                StoreOnly = StoreOnly(Str(f, "external_url"), Str(f, "download_url")),
            };

            // Difficulty from the file: only the instruments this chart really has.
            foreach (var property in f.Properties())
            {
                if (!property.Name.StartsWith("diff_", StringComparison.Ordinal)) continue;
                long? value = Coerce(property.Value);
                if (value.HasValue) song.Difficulties[property.Name.Substring(5)] = (int) value.Value;
            }
            return song;
        }

        /// <summary>
        /// From the file's <c>difficulties</c> (per part, which of e/m/h/x exist): true if every charted part has all
        /// four, false if any has fewer; else from <c>has_reductions</c> (1: easier difficulties were charted).
        /// </summary>
        private static bool? AllDifficulties(JObject f)
        {
            if (f["difficulties"] is JObject parts)
            {
                bool any = false, all = true;
                foreach (var part in parts.Properties())
                {
                    if (!(part.Value is JObject levels) || !levels.HasValues) continue; // not charted
                    any = true;
                    foreach (var level in new[] { "e", "m", "h", "x" })
                        if (Coerce(levels[level]) != 1) all = false;
                }
                if (any) return all;
            }
            long? reductions = Coerce(f["has_reductions"]);
            return reductions == 1 ? true : (bool?) null;
        }

        /// <summary>
        /// Store hosts official DLC links to. Checked live (2026-12-20, 300 files): official Harmonix DLC points at
        /// marketplace.xbox.com or says "none"; community charts point at Google Drive, MediaFire, Dropbox and other
        /// file hosts, which stay.
        /// </summary>
        private static readonly string[] StoreHosts =
            { "xbox.com", "microsoft.com", "playstation.com", "nintendo.com", "steampowered.com", "apple.com" };

        /// <summary>Nothing downloadable: the file's link goes to a store, or there's no link ("none").</summary>
        internal static bool StoreOnly(string externalUrl, string downloadUrl)
        {
            foreach (var url in new[] { externalUrl, downloadUrl })
            {
                string u = (url ?? "").Trim();
                if (u.Equals("none", StringComparison.OrdinalIgnoreCase)) return true;
                if (Uri.TryCreate(u, UriKind.Absolute, out var uri) &&
                    StoreHosts.Any(h => uri.Host == h || uri.Host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase)))
                    return true;
            }
            return false;
        }

        private static string Html(string text) => text.IndexOf('&') >= 0 ? System.Net.WebUtility.HtmlDecode(text).Trim() : text;

        /// <summary>An absolute http(s) address, or empty ("none" and other placeholders aren't links).</summary>
        private static string WebUrl(string url)
        {
            string u = (url ?? "").Trim();
            return Uri.TryCreate(u, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) ? u : "";
        }

        // ------------------------------------------------------------ coercion

        /// <summary>A field as text: numbers and booleans become their text, anything else empty.</summary>
        internal static string Str(JObject o, string key)
        {
            var token = o?[key];
            switch (token?.Type)
            {
                case JTokenType.String: return ((string) token).Trim();
                case JTokenType.Integer:
                case JTokenType.Float:
                case JTokenType.Boolean:
                    return Convert.ToString(((JValue) token).Value, CultureInfo.InvariantCulture);
                default: return "";
            }
        }

        /// <summary>A field as a whole number: numeric strings are parsed, decimals truncated, anything else null.</summary>
        internal static long? Long(JObject o, string key) => Coerce(o?[key]);

        private static long? Coerce(JToken token)
        {
            switch (token?.Type)
            {
                case JTokenType.Integer:
                    return (long) token;
                case JTokenType.Float:
                    return (long) (double) token;
                case JTokenType.String:
                    string s = ((string) token).Trim();
                    if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l)) return l;
                    if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double dbl)) return (long) dbl;
                    return null;
                default:
                    return null;
            }
        }

        /// <summary>A person may be a plain string or an object with a <c>name</c>.</summary>
        private static string Name(JToken token) => token switch
        {
            JValue value when value.Type == JTokenType.String => ((string) value).Trim(),
            JObject obj => Str(obj, "name"),
            _ => "",
        };

        /// <summary>A date, unless it's the 0000-00-00 placeholder or empty.</summary>
        private static string Dated(string s) => s.Length == 0 || s.StartsWith("0000", StringComparison.Ordinal) ? null : s;

        private static string FirstNonEmpty(string a, string b) => a.Length > 0 ? a : b;

        /// <summary>Makes a site-relative path absolute.</summary>
        internal static string Absolutize(string url)
        {
            url = (url ?? "").Trim();
            if (url.Length == 0) return "";
            if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return url;
            return BaseUrl + "/" + url.TrimStart('/');
        }
    }
}
