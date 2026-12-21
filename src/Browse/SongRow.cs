using System;
using System.Collections.Generic;
using YargSongBrowser.Downloads;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Browse
{
    /// <summary>What confirming a song's row does, given where its download stands.</summary>
    public enum RowAction
    {
        /// <summary>Not downloaded: queue it.</summary>
        Download,
        /// <summary>Queued, downloading or installing: nothing until it finishes.</summary>
        Busy,
        /// <summary>In the download folder and current.</summary>
        Installed,
        /// <summary>In the download folder, but the source has a newer version of the file.</summary>
        Update,
        /// <summary>The last attempt failed or was cancelled.</summary>
        Retry,
        /// <summary>Hosted somewhere else (e.g. Google Drive): open it in the web browser.</summary>
        OpenExternal,
        /// <summary>Not downloaded here, but the library has another chart of the song: still downloadable.</summary>
        OtherChartInLibrary,
        /// <summary>Downloaded, but YARG's scanner rejected it (encrypted audio, no notes...).</summary>
        CantPlay,
    }

    /// <summary>The text of one result row and its download status, without Unity (rich text tags are TextMeshPro's).</summary>
    public static class SongRow
    {
        public const string Muted = "#9fb3c8";
        public const string Dim = "#7f8fa0";
        public const string Good = "#80e080";
        public const string Warn = "#ffc060";
        public const string Bad = "#ff8080";

        /// <summary>One line: title, artist, then charter, format, length and the chosen instrument's difficulty.</summary>
        public static string Label(SongFile song, string instrument)
        {
            var details = new List<string>();
            if (song.Charter.Length > 0) details.Add(Escape(song.Charter));
            details.Add(song.IsCon == true ? $"<color={Warn}>RB CON</color>" : FormatName(song.GameFormat));
            if (song.SongLengthSeconds is long seconds && seconds > 0) details.Add($"{seconds / 60}:{seconds % 60:00}");
            if (instrument != null && song.Difficulty(instrument) is int difficulty)
                details.Add(difficulty < 0 ? $"no {instrument}" : $"{Capitalize(instrument)} {difficulty}");
            details.RemoveAll(string.IsNullOrEmpty);

            string title = song.Title.Length > 0 ? song.Title : "(untitled)";
            string artist = song.Artist.Length > 0 ? $"  <color={Muted}>{Escape(song.Artist)}</color>" : "";
            return $"{Escape(title)}{artist}   <size=70%><color={Dim}>{string.Join(" · ", details)}</color></size>";
        }

        /// <summary>
        /// What says how good a chart is, for the sidebar: "15 Thanks · 345 Downloads · All Difficulties · Multitrack".
        /// Only what the source gave.
        /// </summary>
        public static string Quality(SongFile song)
        {
            var parts = new List<string>();
            if (song.Thanks is long thanks) parts.Add(thanks == 1 ? "1 Thank" : $"{thanks:N0} Thanks");
            if (song.Downloads is long downloads) parts.Add(downloads == 1 ? "1 Download" : $"{downloads:N0} Downloads");
            if (song.AllDifficulties == true) parts.Add("All Difficulties");
            else if (song.AllDifficulties == false) parts.Add("Expert Only");
            string audio = song.AudioType switch
            {
                "full" => "Multitrack",
                "partial" => "Partial Multitrack",
                "karaoke" => "Karaoke",
                _ => null,
            };
            if (audio != null) parts.Add(audio);
            return string.Join(" · ", parts);
        }

        /// <summary>The row's short version: thanks, as that's what tells charts of the same song apart. Empty when unknown.</summary>
        public static string ThanksShort(SongFile song) =>
            song.Thanks is long thanks ? (thanks == 1 ? "1 Thank" : $"{thanks:N0} Thanks") : "";

        /// <summary>"3 Other Charts of This Song", or empty.</summary>
        public static string OtherCharts(SongFile song) => song.OtherCharts switch
        {
            null or <= 0 => "",
            1 => "1 Other Chart of This Song",
            long n => $"{n:N0} Other Charts of This Song",
        };

        public static string FormatName(string gameFormat) => (gameFormat ?? "").ToLowerInvariant() switch
        {
            "" => "",
            "ch" => "CH",
            _ => gameFormat.ToUpperInvariant(),
        };

        /// <summary>Where the song's download stands, from the queue's item for it (if any) and the installed index.</summary>
        /// <param name="library">Whether the player's YARG library already has this song (<see cref="LibraryIndex"/>).</param>
        /// <param name="cantPlay">YARG's scanner rejected the downloaded copy.</param>
        public static RowAction Action(SongFile song, DownloadItem item, InstalledSong installed, LibraryState library = LibraryState.None,
            bool cantPlay = false)
        {
            if (item != null)
            {
                switch (item.State)
                {
                    case DownloadState.Queued:
                    case DownloadState.Downloading:
                    case DownloadState.Installing:
                    case DownloadState.Installed:
                    case DownloadState.FindingVideo:
                    case DownloadState.Scanning:
                        return RowAction.Busy;
                    case DownloadState.Failed:
                        return RowAction.Retry;
                    case DownloadState.External:
                        return RowAction.OpenExternal;
                }
            }
            if (installed != null)
            {
                if (installed.IsOutdated(song)) return RowAction.Update;
                return cantPlay ? RowAction.CantPlay : RowAction.Installed;
            }
            if (item != null && item.State == DownloadState.InLibrary) return RowAction.Installed;
            if (library == LibraryState.SameChart) return RowAction.Installed;
            if (song.IsExternal && !Sources.FileHosts.HostLink.Parse(song.ExternalUrl).Downloadable) return RowAction.OpenExternal;
            return library == LibraryState.OtherChart ? RowAction.OtherChartInLibrary : RowAction.Download;
        }

        /// <summary>The short status shown on the row's button.</summary>
        public static string Status(RowAction action, DownloadItem item) => action switch
        {
            RowAction.Busy when item?.State == DownloadState.Downloading =>
                item.Progress is double p ? $"{(int) (p * 100)}%" : Megabytes(item.Bytes),
            RowAction.Busy when item?.State == DownloadState.FindingVideo => "Finding Video",
            RowAction.Busy when item?.State is DownloadState.Installing or DownloadState.Installed or DownloadState.Scanning => "Processing",
            RowAction.Busy => "Queued",
            RowAction.Installed => "In Library",
            RowAction.Update => "Update",
            RowAction.Retry => "Retry",
            RowAction.OpenExternal => "Open Link",
            RowAction.OtherChartInLibrary => "Other Chart in Library",
            RowAction.CantPlay => "Can't Play",
            _ => "Download",
        };

        private static string Megabytes(long bytes) => $"{bytes / (1024.0 * 1024.0):0.0} MB";

        private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        /// <summary>Stops song text from being read as TextMeshPro tags.</summary>
        public static string Escape(string text) => (text ?? "").Replace("<", "<noparse><</noparse>");
    }
}
