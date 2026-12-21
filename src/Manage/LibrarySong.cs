using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YargSongBrowser.Downloads;

namespace YargSongBrowser.Manage
{
    /// <summary>How a song is stored, which decides what can be done to it.</summary>
    public enum SongKind
    {
        /// <summary>An unpacked chart: a folder with a song.ini (YARG's <c>EntryType.Ini</c>).</summary>
        Folder,
        /// <summary>A .sng file: one file, any video is inside it.</summary>
        Sng,
        /// <summary>An extracted Rock Band CON: a folder with songs/songs.dta.</summary>
        ExCon,
        /// <summary>A packed Rock Band CON: one file that may hold many songs; videos go beside it.</summary>
        Con,
    }

    /// <summary>
    /// One song of YARG's library, copied out of YARG's entry on the main thread so the Library screen can work with it
    /// anywhere (no YARG or Unity types).
    /// </summary>
    public sealed class LibrarySong
    {
        /// <summary>YARG's chart hash, as hex: the same chart has the same hash wherever it is.</summary>
        public string Hash = "";
        public string Title = "", Artist = "", Album = "", Charter = "", Genre = "", Source = "", Playlist = "";
        public int? Year;
        public long LengthMs;
        public SongKind Kind;

        /// <summary>
        /// YARG's <c>ActualLocation</c>: the folder of an unpacked chart or extracted CON, the .sng file, or the CON file.
        /// </summary>
        public string Location = "";

        /// <summary>A packed CON song's folder name inside the CON (YARG's <c>SubName</c>), which names its video.</summary>
        public string SubName = "";

        /// <summary>
        /// Identifies the song across sessions: its place, plus its sub name in a CON (all songs of a CON share its path).
        /// </summary>
        public string Key => Kind == SongKind.Con ? Location + "|" + SubName : Location;

        public string Display => Artist.Length > 0 ? Artist + " - " + Title : Title;

        /// <summary>
        /// The file or folder that removing the song moves: the chart folder, the .sng, or the CON (with every song in it).
        /// </summary>
        public string RemovablePath => Location;

        /// <summary>Whether YARG has a video to play for it; null when that can't be told without opening it (a .sng).</summary>
        public bool? HasVideo()
        {
            try
            {
                switch (Kind)
                {
                    case SongKind.Folder:
                    case SongKind.ExCon:
                        return SongVideos.HasVideo(Location);
                    case SongKind.Con:
                        return ConVideos.HasVideo(Location, new DtaSong { ShortName = SubName, Location = "songs/" + SubName + "/" + SubName });
                    default:
                        return null;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// The video files YARG would play for this song, which Delete Video removes. For a CON song only its own
        /// (<c>&lt;subName&gt;.*</c>): a video named for the CON or the folder belongs to every song beside it.
        /// </summary>
        public List<string> VideoFiles()
        {
            var files = new List<string>();
            try
            {
                switch (Kind)
                {
                    case SongKind.Folder:
                    case SongKind.ExCon:
                        if (Directory.Exists(Location)) files.AddRange(Directory.EnumerateFiles(Location).Where(SongVideos.IsVideoFile));
                        break;
                    case SongKind.Con:
                        string folder = Path.GetDirectoryName(Location) ?? "";
                        if (Directory.Exists(folder))
                            files.AddRange(Directory.EnumerateFiles(folder).Where(f =>
                                string.Equals(Path.GetFileNameWithoutExtension(f), SubName, StringComparison.Ordinal) &&
                                VideoExtensions.Contains(Path.GetExtension(f).ToLowerInvariant())));
                        break;
                }
            }
            catch (Exception)
            {
                // Unreadable folder: nothing to delete.
            }
            return files;
        }

        /// <summary>chvideo can give it a video: an unpacked chart, or a song in a packed or extracted CON.</summary>
        public bool CanTakeVideo => Kind != SongKind.Sng;

        /// <summary>The folder chvideo is run for: the chart's own, or the one holding the CON or the extracted CON's songs.dta.</summary>
        public string VideoFolder => Kind == SongKind.Folder ? Location : Path.GetDirectoryName(Location) ?? "";

        /// <summary>
        /// For a CON song, which package it's in: the CON file, or the extracted CON's songs.dta (null if that's
        /// missing). Null for an unpacked chart.
        /// </summary>
        public string VideoPackage => Kind switch
        {
            SongKind.Con => Location,
            SongKind.ExCon => ExConVideos.SongListFor(Location),
            _ => null,
        };

        internal static readonly string[] VideoExtensions = { ".mp4", ".mov", ".webm", ".mkv" };
    }
}
