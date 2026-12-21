using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using YargSongBrowser.Downloads;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Manage
{
    /// <summary>The Library screen's lists, switched with Blue (Crono141, 2026-12-21).</summary>
    public enum LibraryView
    {
        InProgress,
        Failed,
        AllSongs,
        Downloaded,
        Duplicates,
        NoVideo,
        Hidden,
        Removed,
    }

    /// <summary>One song row of the Library screen, whichever list it's in.</summary>
    public sealed class LibraryRow
    {
        public LibraryView View;
        /// <summary>The header it's listed under.</summary>
        public string Section = "";
        /// <summary>The library song (or the hidden one), when it is one.</summary>
        public LibrarySong Song;
        /// <summary>What's known of its download, if it was downloaded with the browser or is downloading.</summary>
        public DownloadEntry Download;
        public HiddenSong Hidden;
        public RemovedSong Removed;
        /// <summary>Whether it has a video; null when unknown (a .sng) or not a song yet.</summary>
        public bool? HasVideo;

        /// <summary>Unique within a list, the same across rebuilds: for keeping the selection.</summary>
        public string Key = "";

        public string Artist => Song?.Artist ?? Removed?.Artist ?? Download?.Song.Artist ?? "";
        public string Title => Song?.Title ?? Removed?.Title ?? Download?.Song.Title ?? "";

        /// <summary>
        /// The song as the page's rows and sidebar show one: the download's own details where there's a download (album
        /// art, store links), else the library's.
        /// </summary>
        public SongFile ToSongFile()
        {
            if (Download != null && (Song == null || Download.Installed != null || Download.Item != null))
            {
                return Download.Song;
            }
            if (Song != null)
            {
                return new SongFile
                {
                    Source = "library",
                    FileId = Song.Key,
                    Title = Song.Title,
                    Artist = Song.Artist,
                    Album = Song.Album,
                    Genre = Song.Genre,
                    Charter = Song.Charter,
                    Origin = Song.Source,
                    Year = Song.Year,
                    SongLengthSeconds = Song.LengthMs > 0 ? Song.LengthMs / 1000 : (long?) null,
                    IsCon = Song.Kind == SongKind.Con,
                    HasVideo = HasVideo == true,
                };
            }
            return new SongFile { Source = "library", FileId = Removed?.Id ?? Key, Title = Removed?.Title ?? "", Artist = Removed?.Artist ?? "", Charter = Removed?.Charter ?? "" };
        }
    }

    /// <summary>What the Library screen's lists are built from. Read on the main thread, built on the thread pool.</summary>
    public sealed class LibraryInput
    {
        /// <summary>YARG's library as it shows it (hidden songs left out).</summary>
        public IReadOnlyList<LibrarySong> Songs = Array.Empty<LibrarySong>();
        /// <summary>The downloads, as the Downloads screen lists them (<see cref="DownloadsList.Build"/>).</summary>
        public IReadOnlyList<DownloadEntry> Downloads = Array.Empty<DownloadEntry>();
        public IReadOnlyList<HiddenSong> Hidden = Array.Empty<HiddenSong>();
        public IReadOnlyList<RemovedSong> Removed = Array.Empty<RemovedSong>();
        /// <summary>Whether a song has a video; called off the main thread, once per song per build.</summary>
        public Func<LibrarySong, bool?> HasVideo = s => s.HasVideo();
    }

    /// <summary>Builds the Library screen's lists, without Unity.</summary>
    public static class LibraryViews
    {
        public static readonly LibraryView[] All = (LibraryView[]) Enum.GetValues(typeof(LibraryView));

        public static string Title(LibraryView view) => view switch
        {
            LibraryView.InProgress => "In Progress",
            LibraryView.Failed => "Failed Downloads",
            LibraryView.AllSongs => "All Songs",
            LibraryView.Downloaded => "Downloaded",
            LibraryView.Duplicates => "Duplicates",
            LibraryView.NoVideo => "No Video",
            LibraryView.Hidden => "Hidden",
            _ => "Removed",
        };

        /// <summary>What each list is for, in the view picker.</summary>
        public static string Description(LibraryView view) => view switch
        {
            LibraryView.InProgress => "Downloads queued or on their way into the library",
            LibraryView.Failed => "Downloads that failed or were cancelled, to retry",
            LibraryView.AllSongs => "Every song in YARG's library",
            LibraryView.Downloaded => "Songs downloaded with the Song Browser",
            LibraryView.Duplicates => "Songs in the library more than once",
            LibraryView.NoVideo => "Songs that could get a music video",
            LibraryView.Hidden => "Songs hidden from YARG's library",
            _ => "Songs moved to the Removed Songs folder",
        };

        /// <summary>
        /// Everything for every list, worked out once: the songs' videos are looked up a single time, then each list is a
        /// selection of the same rows.
        /// </summary>
        public static Dictionary<LibraryView, List<LibraryRow>> BuildAll(LibraryInput input)
        {
            var videos = new Dictionary<LibrarySong, bool?>();
            bool? Video(LibrarySong song)
            {
                if (!videos.TryGetValue(song, out var has)) videos[song] = has = SafeVideo(input.HasVideo, song);
                return has;
            }
            return All.ToDictionary(v => v, v => Build(v, input, Video));
        }

        public static List<LibraryRow> Build(LibraryView view, LibraryInput input) => Build(view, input, s => SafeVideo(input.HasVideo, s));

        private static bool? SafeVideo(Func<LibrarySong, bool?> check, LibrarySong song)
        {
            try { return check(song); }
            catch (Exception) { return null; }
        }

        private static List<LibraryRow> Build(LibraryView view, LibraryInput input, Func<LibrarySong, bool?> video)
        {
            switch (view)
            {
                case LibraryView.InProgress:
                    return input.Downloads.Where(d => d.Section == DownloadsSection.InProgress)
                        .Select(d => new LibraryRow { View = view, Section = Title(view), Download = d, Key = "Download:" + d.Key })
                        .ToList();
                case LibraryView.Failed:
                    return input.Downloads.Where(d => d.Section == DownloadsSection.Failed)
                        .Select(d => new LibraryRow { View = view, Section = "Failed or Cancelled", Download = d, Key = "Download:" + d.Key })
                        .ToList();
                case LibraryView.AllSongs:
                    return ByArtist(input.Songs).Select(s => SongRow(view, s, video, LetterOf(s.Artist))).ToList();
                case LibraryView.NoVideo:
                    return ByArtist(input.Songs.Where(s => s.CanTakeVideo))
                        .Select(s => SongRow(view, s, video, LetterOf(s.Artist)))
                        .Where(r => r.HasVideo == false)
                        .ToList();
                case LibraryView.Duplicates:
                    return Duplicates(input.Songs, video);
                case LibraryView.Downloaded:
                    return Downloaded(input, video);
                case LibraryView.Hidden:
                    return input.Hidden
                        .Select(h => h.ToSong())
                        .OrderBy(s => SortName(s.Artist), Names).ThenBy(s => s.Title, Names)
                        .Select(s => new LibraryRow
                        {
                            View = view,
                            Section = LetterOf(s.Artist),
                            Song = s,
                            Hidden = input.Hidden.First(h => h.Hash == s.Hash),
                            Key = "Hidden:" + s.Hash,
                        })
                        .ToList();
                default:
                    return input.Removed
                        .OrderByDescending(r => r.At)
                        .Select(r => new LibraryRow { View = view, Section = MonthOf(r.At), Removed = r, Key = "Removed:" + r.Id })
                        .ToList();
            }
        }

        /// <summary>Names in A-Z order with case and accents ignored ("Ánimo" beside "Anthrax").</summary>
        private static readonly StringComparer Names =
            StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);

        private static IEnumerable<LibrarySong> ByArtist(IEnumerable<LibrarySong> songs) => songs
            .OrderBy(s => SortName(s.Artist), Names)
            .ThenBy(s => s.Title, Names)
            .ThenBy(s => s.Charter, Names);

        private static LibraryRow SongRow(LibraryView view, LibrarySong song, Func<LibrarySong, bool?> video, string section) => new LibraryRow
        {
            View = view,
            Section = section,
            Song = song,
            HasVideo = video(song),
            Key = "Song:" + song.Hash + "|" + song.Key,
        };

        /// <summary>
        /// Songs whose artist and full title match (case, accents and punctuation ignored), each set under a header with
        /// how many copies there are. A "(2x Bass Pedal)" chart is a different song from the plain one here.
        /// </summary>
        private static List<LibraryRow> Duplicates(IEnumerable<LibrarySong> songs, Func<LibrarySong, bool?> video)
        {
            var rows = new List<LibraryRow>();
            var groups = songs
                .Where(s => s.Title.Length > 0)
                .GroupBy(s => Letters(s.Artist) + "|" + Letters(s.Title))
                .Where(g => g.Count() > 1)
                .OrderBy(g => SortName(g.First().Artist), Names)
                .ThenBy(g => g.First().Title, Names);
            foreach (var group in groups)
            {
                var first = group.First();
                string header = $"{first.Display}  ·  {group.Count()} copies";
                rows.AddRange(group.OrderBy(s => s.Charter, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Location, StringComparer.Ordinal)
                    .Select(s => SongRow(LibraryView.Duplicates, s, video, header)));
            }
            return rows;
        }

        /// <summary>
        /// Every download, newest first, under its month: each library song it became (a CON pack is several), or the
        /// download itself when YARG has no song from it (it can't play it, or it's hidden).
        /// </summary>
        private static List<LibraryRow> Downloaded(LibraryInput input, Func<LibrarySong, bool?> video)
        {
            var rows = new List<LibraryRow>();
            var songs = input.Songs.ToList();
            foreach (var download in input.Downloads.Where(d => d.Section == DownloadsSection.Downloaded))
            {
                string folder = download.Folder;
                string month = download.At is DateTime at ? MonthOf(at) : "Downloaded";
                var mine = string.IsNullOrEmpty(folder)
                    ? new List<LibrarySong>()
                    : songs.Where(s => DownloadFolderRules.IsSameOrInside(s.Location, folder)).ToList();
                if (mine.Count > 0)
                {
                    foreach (var song in mine.OrderBy(s => s.Title, StringComparer.OrdinalIgnoreCase))
                    {
                        var row = SongRow(LibraryView.Downloaded, song, video, month);
                        row.Download = download;
                        rows.Add(row);
                    }
                    continue;
                }
                var hidden = string.IsNullOrEmpty(folder)
                    ? null
                    : input.Hidden.FirstOrDefault(h => DownloadFolderRules.IsSameOrInside(h.Location, folder));
                rows.Add(new LibraryRow
                {
                    View = LibraryView.Downloaded,
                    Section = month,
                    Download = download,
                    Hidden = hidden,
                    Song = hidden?.ToSong(),
                    Key = "Download:" + download.Key,
                });
            }
            return rows;
        }

        // ------------------------------------------------------------ searching

        /// <summary>The rows whose artist, title, album, charter or file name contain every word of <paramref name="query"/>.</summary>
        public static List<LibraryRow> Search(IEnumerable<LibraryRow> rows, string query)
        {
            var words = (query ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(Letters).Where(w => w.Length > 0).ToList();
            if (words.Count == 0) return rows.ToList();
            return rows.Where(r =>
            {
                string text = Letters(string.Join(" ", r.Artist, r.Title, r.Song?.Album, r.Song?.Charter ?? r.Download?.Song.Charter,
                    r.Song != null ? System.IO.Path.GetFileName(r.Song.Location) : null));
                return words.All(w => text.Contains(w));
            }).ToList();
        }

        // ------------------------------------------------------------ wording

        /// <summary>The header letter for an artist: A to Z, else #. A leading "The " doesn't count.</summary>
        public static string LetterOf(string artist)
        {
            string name = SortName(artist);
            foreach (char c in name.Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                if (c >= 'a' && c <= 'z') return char.ToUpperInvariant(c).ToString();
                if (c >= 'A' && c <= 'Z') return c.ToString();
                if (char.IsWhiteSpace(c)) continue;
                return "#";
            }
            return "#";
        }

        private static string SortName(string artist)
        {
            string a = (artist ?? "").Trim();
            return a.StartsWith("The ", StringComparison.OrdinalIgnoreCase) && a.Length > 4 ? a.Substring(4) : a;
        }

        public static string MonthOf(DateTime at) => at.ToLocalTime().ToString("MMMM yyyy", CultureInfo.InvariantCulture);

        /// <summary>Lower-case letters and digits only, accents dropped: for matching names.</summary>
        public static string Letters(string text)
        {
            var sb = new StringBuilder();
            foreach (char c in (text ?? "").Normalize(NormalizationForm.FormD))
            {
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }
    }
}
