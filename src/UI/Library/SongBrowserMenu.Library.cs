using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using YARG.Core.Input;
using YARG.Helpers;
using YARG.Menu;
using YARG.Menu.Data;
using YARG.Menu.ListMenu;
using YARG.Menu.Navigation;
using YARG.Menu.MusicLibrary;
using YargSongBrowser.Browse;
using YargSongBrowser.Downloads;
using YargSongBrowser.Game;
using YargSongBrowser.Manage;

namespace YargSongBrowser.UI.Library
{
    /// <summary>
    /// The Library screen (1.6.0, Crono141, 2026-12-21; the Downloads screen of 1.5.0 grown up): the same page listing
    /// the downloads and YARG's whole library, one list at a time (Blue switches: In Progress, Failed, All Songs,
    /// Downloaded, Duplicates, No Video, Hidden, Removed), with the details in the sidebar.
    ///
    /// Green opens the selected song's actions (find or delete its video, hide it, remove it, put it back...), Yellow
    /// finds its video or a different one, Orange has the list's options, the search box searches the list, Red goes back.
    /// The lists of library songs are built on the thread pool (each song's video is looked up once) whenever YARG's
    /// library, the player's choices or the downloads change; the download lists are read every quarter second.
    /// </summary>
    internal sealed partial class SongBrowserMenu
    {
        private static LibraryView? _openLibrary;
        private static bool _openLibraryOnly, _openBrowser;
        private static string _openSearch;

        /// <summary>Opened as Quickplay's Manage Library: Back goes back to Quickplay rather than to the browser.</summary>
        private bool _libraryOnly;

        /// <summary>
        /// Opened from Quickplay's Search Stores row: Red goes straight back to Quickplay, where the search still shows
        /// (with anything just downloaded in it), rather than clearing the store search first (Crono141, 2026-12-21).
        /// </summary>
        private bool _backToQuickplay;
        private LibraryView _view = LibraryView.Downloaded;
        private string _libraryQuery = "";
        private string _rowsShape;
        private float _nextLibraryUpdate;
        private List<LibraryRow> _rows = new List<LibraryRow>();

        // The lists of library songs, built off the main thread from the inputs below; rebuilt when one changes.
        private Dictionary<LibraryView, List<LibraryRow>> _built = new Dictionary<LibraryView, List<LibraryRow>>();
        private string _builtFrom, _buildingFrom;
        private int _buildNumber;
        private object _songsArray;
        private List<LibrarySong> _songs = new List<LibrarySong>();
        private List<DownloadEntry> _downloadEntries = new List<DownloadEntry>();
        private readonly ConcurrentDictionary<string, bool?> _videoCache = new ConcurrentDictionary<string, bool?>(StringComparer.Ordinal);
        private int _videoCacheEpoch = -1;
        private readonly Dictionary<string, InstalledIndex> _earlierIndexes = new Dictionary<string, InstalledIndex>(StringComparer.Ordinal);
        private int _earlierIndexesEpoch = -1;

        private static LibraryChoices Choices => DownloadLibrary.Choices;

        // ------------------------------------------------------------ opening

        /// <summary>
        /// Opens the Library screen: from a download's toast, or More Options. In Progress while anything is downloading,
        /// else Downloaded. Switches the page if it's showing, otherwise opens it there. Only from the menus.
        /// </summary>
        public static void OpenDownloads() => OpenLibrary(DefaultView());

        /// <summary>
        /// Builds the page into YARG's menus if this menu scene doesn't have it yet. YARG rebuilds every menu after a
        /// song and goes straight back to Quickplay, so the main menu never starts and the page (built when it does)
        /// would be missing: "Failed to open menu 4361" (Crono141, 2026-12-21). False if it can't be built.
        /// </summary>
        private static bool EnsurePage()
        {
            if (MenuManager.Instance == null) return false;
            if (Create(MenuManager.Instance)) return true;
            Notify.Error("The Song Browser page couldn't be built. Details are in the BepInEx log.");
            return false;
        }

        /// <summary>Quickplay's More Options → Manage Library.</summary>
        public static void OpenLibraryFromQuickplay()
        {
            _openLibraryOnly = true;
            OpenLibrary(LibraryView.AllSongs); // Crono141: the whole library first; downloads are a Blue away
        }

        /// <summary>
        /// Quickplay's More Options → Download Songs (<paramref name="search"/> null), or the Search Stores row: the
        /// browser, searching both stores for <paramref name="search"/>.
        /// </summary>
        public static void OpenBrowser(string search)
        {
            try
            {
                var page = FindAnyObjectByType<SongBrowserMenu>(FindObjectsInactive.Exclude);
                if (page != null && page.isActiveAndEnabled)
                {
                    page.SetLibraryMode(false, page._view);
                    if (search != null) page.SearchFor(search);
                    return;
                }
                if (!EnsurePage()) return;
                _openBrowser = true;
                _openSearch = search;
                MenuManager.Instance.PushMenu(MenuId);
            }
            catch (Exception e)
            {
                _openBrowser = false;
                _openSearch = null;
                Plugin.Log.LogWarning($"Couldn't open the Song Browser: {e.Message}");
            }
        }

        /// <summary>Puts <paramref name="text"/> in the search box and searches the stores.</summary>
        private void SearchFor(string text)
        {
            if (_searchField == null) return;
            _searchField.SetTextWithoutNotify(text);
            Search();
        }

        /// <summary>Called first thing when the page opens: which mode, and what to search, the way in asked for.</summary>
        private void TakeOpenRequest()
        {
            _libraryOnly = false;
            _backToQuickplay = false;
            if (_openLibrary is LibraryView view)
            {
                _openLibrary = null;
                _downloads = true;
                _view = view;
                _libraryOnly = _openLibraryOnly;
            }
            else if (_openBrowser)
            {
                _downloads = false;
                // ApplyModeLook puts the browser's last search in the box, and Search reads it from there.
                if (_openSearch != null) _lastSearchText = _openSearch;
                _backToQuickplay = _openSearch != null;
            }
            _openLibraryOnly = false;
        }

        /// <summary>A search was asked for by the way in (the Search Stores row): run it even if results are showing.</summary>
        private bool TakeOpenSearch()
        {
            bool search = _openBrowser && _openSearch != null;
            _openBrowser = false;
            _openSearch = null;
            return search;
        }

        public static void OpenLibrary(LibraryView view)
        {
            try
            {
                var page = FindAnyObjectByType<SongBrowserMenu>(FindObjectsInactive.Exclude);
                if (page != null && page.isActiveAndEnabled)
                {
                    page.SetLibraryMode(true, view);
                    return;
                }
                if (!EnsurePage()) return;
                _openLibrary = view;
                MenuManager.Instance.PushMenu(MenuId);
            }
            catch (Exception e)
            {
                _openLibrary = null;
                Plugin.Log.LogWarning($"Couldn't open the Library screen: {e.Message}");
            }
        }

        private static LibraryView DefaultView() =>
            Services.Queue?.Items.Any(i => !i.IsFinished) == true ? LibraryView.InProgress : LibraryView.Downloaded;

        private void SetLibraryMode(bool on, LibraryView view)
        {
            bool switching = _downloads != on;
            _downloads = on;
            if (on) _view = view;
            _rowsShape = null;
            _drawnVersion = -1;
            _drawnQuery = -1; // back in the browser: start at the first song
            if (switching)
            {
                ApplyModeLook();
                SetNavigationScheme();
            }
            if (!on)
            {
                _sidebar?.ShowDetails(null);
                if (!Results.Started) Search();
            }
            Refresh(force: true);
        }

        /// <summary>The header names the mode; the search box searches the browser's stores or the Library's list.</summary>
        private void ApplyModeLook()
        {
            if (_title != null) _title.text = _downloads ? "Library" : "Song Browser";
            if (_searchField != null)
            {
                if (!_searchField.gameObject.activeSelf) _searchField.gameObject.SetActive(true);
                _searchField.SetTextWithoutNotify(_downloads ? _libraryQuery : _lastSearchText);
                if (_searchField.placeholder is TMPro.TMP_Text placeholder)
                    placeholder.text = _downloads ? "Search this list..." : "Search all stores...";
            }
            if (_downloads) _preview.Stop();
        }

        /// <summary>Red: clears the list's search first, then goes back to the Song Browser.</summary>
        private void LibraryBack()
        {
            if (_libraryQuery.Length > 0)
            {
                _libraryQuery = "";
                if (_searchField != null) _searchField.SetTextWithoutNotify("");
                Refresh(force: true);
                return;
            }
            if (_libraryOnly)
            {
                MenuManager.Instance.PopMenu(); // back to Quickplay, where Manage Library was chosen
                return;
            }
            SetLibraryMode(false, _view);
        }

        private void SearchLibrary(string text)
        {
            text = (text ?? "").Trim();
            if (text == _libraryQuery) return;
            _libraryQuery = text;
            _rowsShape = null;
            Refresh(force: true);
        }

        private void SetLibraryScheme()
        {
            var entries = new List<NavigationScheme.Entry>
            {
                new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Up", ctx =>
                {
                    SetWrapAroundState(!ctx.IsRepeat);
                    SelectedIndex--;
                }),
                new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Down", ctx =>
                {
                    SetWrapAroundState(!ctx.IsRepeat);
                    SelectedIndex++;
                }),
                new NavigationScheme.Entry(MenuAction.Left, "Menu.MusicLibrary.SkipSection", PreviousSection),
                new NavigationScheme.Entry(MenuAction.Right, "Menu.MusicLibrary.SkipSection", NextSection),
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Confirm", ConfirmSelected, hide: true),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", BackOrClearSearch, hide: true),
                new NavigationScheme.Entry(MenuAction.Yellow, YargLabels.Key("Video", "Menu.Common.Confirm"), VideoForSelected),
                new NavigationScheme.Entry(MenuAction.Blue, YargLabels.Key("Change List", "Menu.MusicLibrary.SortAndFilter"), OpenViewPopup),
                new NavigationScheme.Entry(MenuAction.Orange, "Menu.MusicLibrary.MoreOptions", OpenMoreOptions),
                new NavigationScheme.Entry(MenuAction.Search, "Menu.MusicLibrary.Search", FocusSearch, hide: true),
            };
            if (_scheme != null) Navigator.Instance.RemoveScheme(_scheme);
            _scheme = new NavigationScheme(entries, false);
            _ = Navigator.Instance.PushScheme(_scheme);
        }

        // ------------------------------------------------------------ reading

        /// <summary>The downloads, the current folder's and every earlier download folder's.</summary>
        private List<DownloadEntry> ReadDownloads()
        {
            var installed = new List<InstalledSong>(Services.Index?.All ?? (IEnumerable<InstalledSong>) Array.Empty<InstalledSong>());
            if (_earlierIndexesEpoch != LibraryActions.FilesEpoch)
            {
                _earlierIndexesEpoch = LibraryActions.FilesEpoch;
                _earlierIndexes.Clear();
            }
            foreach (string folder in Choices.EarlierDownloadFolders)
            {
                if (DownloadFolderRules.SamePath(folder, DownloadFolder.Current)) continue;
                if (!_earlierIndexes.TryGetValue(folder, out var index))
                {
                    try { _earlierIndexes[folder] = index = new InstalledIndex(folder); }
                    catch (Exception) { continue; }
                }
                installed.AddRange(index.All);
            }
            return DownloadsList.Build(
                Services.Queue?.Items ?? (IEnumerable<DownloadItem>) Array.Empty<DownloadItem>(),
                installed,
                Services.History.Failed);
        }

        /// <summary>
        /// Reads what the lists come from and starts a build of the library songs' lists if any of it changed: YARG's song
        /// list (a new one after each sort), the player's choices, the downloaded songs, videos and moved files.
        /// </summary>
        private void ReadLibraryInputs(bool force)
        {
            _downloadEntries = ReadDownloads();
            object array = null;
            bool available = Plugin.Hooks == null || Plugin.Hooks.IsFeatureAvailable(HookTargets.LibraryScreen);
            try { if (available) array = YargProbe.LibrarySongs(); }
            catch (Exception e) { Plugin.Log.LogWarning($"Can't read YARG's library for the Library screen: {e.Message}"); }
            if (array != null && !ReferenceEquals(array, _songsArray))
            {
                _songsArray = array;
                try { _songs = YargProbe.LibraryEntries(array); }
                catch (Exception e) { Plugin.Log.LogWarning($"Can't read YARG's library for the Library screen: {e.Message}"); }
            }

            string downloaded = string.Join("|", _downloadEntries.Where(d => d.Section == DownloadsSection.Downloaded).Select(d => d.Key));
            string from = $"{_songs.Count}:{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_songsArray ?? this)}:{Choices.Version}:" +
                          $"{LibraryActions.VideoEpoch}:{LibraryActions.FilesEpoch}:{downloaded.GetHashCode()}";
            if (from == _builtFrom || from == _buildingFrom) return;
            _ = Build(from);
        }

        private async Task Build(string from)
        {
            _buildingFrom = from;
            int number = ++_buildNumber;
            if (_videoCacheEpoch != LibraryActions.VideoEpoch)
            {
                _videoCacheEpoch = LibraryActions.VideoEpoch;
                _videoCache.Clear();
            }
            var input = new LibraryInput
            {
                Songs = _songs,
                Downloads = _downloadEntries,
                Hidden = Choices.Hidden,
                Removed = Choices.Removed,
                HasVideo = song => _videoCache.GetOrAdd(song.Key, _ => song.HasVideo()),
            };
            try
            {
                var built = await Task.Run(() => LibraryViews.BuildAll(input));
                if (this == null || number != _buildNumber) return;
                _built = built;
                _builtFrom = from;
                _buildingFrom = null;
                if (_downloads) Refresh(force: false);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Building the Library screen's lists failed: {e}");
                _buildingFrom = null;
                _builtFrom = from; // don't retry in a loop
            }
        }

        /// <summary>The shown list: the download lists read now, the others from the last build; searched.</summary>
        private List<LibraryRow> CurrentRows()
        {
            List<LibraryRow> rows;
            if (_view == LibraryView.InProgress || _view == LibraryView.Failed)
                rows = LibraryViews.Build(_view, new LibraryInput { Downloads = _downloadEntries });
            else if (!_built.TryGetValue(_view, out rows)) rows = new List<LibraryRow>();
            return LibraryViews.Search(rows, _libraryQuery);
        }

        private int Count(LibraryView view) => view switch
        {
            LibraryView.InProgress => _downloadEntries.Count(d => d.Section == DownloadsSection.InProgress),
            LibraryView.Failed => _downloadEntries.Count(d => d.Section == DownloadsSection.Failed),
            _ => _built.TryGetValue(view, out var rows) ? rows.Count : 0,
        };

        // ------------------------------------------------------------ the list

        private List<ViewType> LibraryViewRows()
        {
            var list = new List<ViewType>();
            string section = null;
            foreach (var row in _rows)
            {
                if (row.Section != section)
                {
                    section = row.Section;
                    list.Add(new SectionRowType(section));
                }
                list.Add(new LibraryRowType(this, row));
            }
            if (list.Count == 0) list.Add(new NoteRowType(EmptyText()));
            return list;
        }

        private string EmptyText()
        {
            if (_libraryQuery.Length > 0) return $"Nothing in {LibraryViews.Title(_view)} matches \"{_libraryQuery}\". Red clears the search.";
            bool building = _buildingFrom != null && _builtFrom == null;
            if (building && _view != LibraryView.InProgress && _view != LibraryView.Failed) return "Reading your library...";
            return _view switch
            {
                LibraryView.InProgress => "Nothing is downloading. Blue shows the other lists.",
                LibraryView.Failed => "No failed downloads.",
                LibraryView.AllSongs => "YARG's library is empty, or still loading.",
                LibraryView.Downloaded => "No downloads yet. Songs you download from the Song Browser show here.",
                LibraryView.Duplicates => "No song is in your library twice.",
                LibraryView.NoVideo => "Every song that can take a music video has one.",
                LibraryView.Hidden => "No hidden songs. Hide one from its actions (Green).",
                _ => "No removed songs.",
            };
        }

        /// <summary>
        /// Reads the lists again (every quarter second while the screen shows). When the same rows are listed in the same
        /// places, they just take their new statuses; otherwise the list is rebuilt, keeping the selection.
        /// </summary>
        private void RefreshLibraryScreen(bool force)
        {
            ReadLibraryInputs(force);
            bool downloadList = _view == LibraryView.InProgress || _view == LibraryView.Failed;
            if (!force && !downloadList && _rowsShape != null && Time.unscaledTime < _nextLibraryUpdate)
            {
                UpdateLibraryHeader();
                return;
            }
            // A list of library songs only changes with a build; its statuses (Finding Video) are looked at every second.
            _nextLibraryUpdate = Time.unscaledTime + 1f;
            var rows = CurrentRows();
            string shape = downloadList
                ? (int) _view + "#" + string.Join("|", rows.Select(r => r.Key))
                : (int) _view + "#" + _builtFrom + "#" + _libraryQuery + "#" + rows.Count;
            if (rows.Count == 0) shape += EmptyText();
            _rows = rows;
            if (force || shape != _rowsShape)
            {
                string selected = _rowsShape != null && shape.StartsWith((int) _view + "#") ? CurrentSelection?.StableId : null;
                int oldIndex = SelectedIndex;
                _rowsShape = shape;
                RequestViewListUpdate();
                if (selected != null && ViewList.Any(v => v.StableId == selected)) SetIndexTo(v => v.StableId == selected);
                else if (selected != null) SetIndexTo(v => v.IsSelectable, Math.Min(Math.Max(oldIndex, 0), Math.Max(ViewList.Count - 1, 0)));
                else SetIndexTo(v => v.IsSelectable);
            }
            else
            {
                var byId = new Dictionary<string, LibraryRow>(StringComparer.Ordinal);
                foreach (var fresh in rows) byId["Library:" + fresh.Key] = fresh;
                foreach (var row in ViewList.OfType<LibraryRowType>())
                    if (byId.TryGetValue(row.StableId, out var fresh)) row.Update(fresh);
                RefreshViewsObjects();
            }
            UpdateLibraryHeader();
            UpdateLibrarySidebar();
        }

        private void UpdateLibraryHeader()
        {
            if (_subHeader != null && _subHeader.text != "Song Browser") _subHeader.text = "Song Browser";
            string text = TextColorer.StyleString(LibraryViews.Title(_view).ToUpperInvariant(), MenuData.Colors.HeaderSecondary, 600);
            if (_libraryQuery.Length > 0)
                text += "   " + TextColorer.StyleString("\"" + SongRow.Escape(_libraryQuery).ToUpperInvariant() + "\"", MenuData.Colors.HeaderTertiary, 500);
            if (_sortHeaderText != null && _sortHeaderText.text != text) _sortHeaderText.text = text;

            int songs = _rows.Count;
            string count = TextColorer.StyleString($"{songs:N0}", MenuData.Colors.HeaderSecondary, 500) + " "
                           + TextColorer.StyleString(songs == 1 ? "SONG" : "SONGS", MenuData.Colors.HeaderTertiary, 600);
            int active = Count(LibraryView.InProgress);
            if (active > 0 && _view != LibraryView.InProgress)
                count += "   " + TextColorer.StyleString($"{active} DOWNLOADING", MenuData.Colors.HeaderTertiary, 500);
            if (_buildingFrom != null) count += "   " + TextColorer.StyleString("READING...", MenuData.Colors.HeaderTertiary, 500);
            if (_songCountText != null && _songCountText.text != count) _songCountText.text = count;
        }

        /// <summary>Blue: pick the list, each with how many songs it has.</summary>
        private void OpenViewPopup() => _popup.Show("Show List", () => LibraryViews.All
            .Select(v => new BrowserPopup.Item($"{LibraryViews.Title(v)}  ({Count(v):N0})", () => SetLibraryMode(true, v), v == _view))
            .ToList());

        // ------------------------------------------------------------ status and sidebar

        /// <summary>The row's status (short) and whether it's good news, bad news, or neither.</summary>
        public static (string Status, int Tone) StatusFor(LibraryRow row)
        {
            if (row.Removed != null) return ("Removed", 0);
            if (row.View == LibraryView.Hidden || (row.Hidden != null && row.View == LibraryView.Downloaded)) return ("Hidden", 0);
            var download = row.Download;
            if (download != null && download.Section != DownloadsSection.Downloaded)
            {
                bool cantPlay = download.Folder != null && DownloadLibrary.CantPlayReason(download.Folder) != null;
                return (DownloadsList.Status(download, cantPlay), DownloadsList.Tone(download, cantPlay));
            }
            var song = row.Song;
            if (song != null && IsFindingVideo(song)) return ("Finding Video", 0);
            if (song == null && download != null)
            {
                if (download.Folder != null && Services.Videos?.IsQueued(download.Folder) == true) return ("Finding Video", 0);
                bool cantPlay = download.Folder != null && DownloadLibrary.CantPlayReason(download.Folder) != null;
                return cantPlay ? ("Can't Play", -1) : ("Not in Library", -1);
            }
            if (row.View == LibraryView.Downloaded) return ("In Library", 1);
            if (song != null && song.Kind == SongKind.Con && row.View != LibraryView.NoVideo) return ("RB CON", 0);
            return ("", 0);
        }

        private static bool IsFindingVideo(LibrarySong song)
        {
            var finder = Services.Videos;
            if (finder == null) return false;
            return song.Kind == SongKind.Folder
                ? finder.IsQueued(song.Location)
                : finder.IsQueued(song.VideoFolder, song.SubName) || finder.IsQueued(song.VideoFolder);
        }

        private void UpdateLibrarySidebar()
        {
            if (_sidebar == null) return;
            var row = CurrentSelection as LibraryRowType;
            _sidebar.Show(row?.File);
            if (row == null)
            {
                _sidebar.ShowDetails(null);
                return;
            }
            _sidebar.ShowDetails(Details(row));
            // Like Green, the button opens the song's actions (Crono141: one place for everything, Play first).
            _sidebar.SetButton("Song Actions", ActionsFor(row).Count > 0);
        }

        private static string Date(DateTime at) =>
            at.ToLocalTime().ToString("MMM d, yyyy  h:mm tt", CultureInfo.InvariantCulture);

        /// <summary>The sidebar's lines: status, dates, why it failed or can't play, its video, where it is.</summary>
        private static string Details(LibraryRowType view)
        {
            var row = view.Row;
            var lines = new List<string>();
            string tone = view.Tone > 0 ? SongRow.Good : view.Tone < 0 ? SongRow.Bad : SongRow.Muted;
            if (view.Status.Length > 0) lines.Add($"<b><color={tone}>{SongRow.Escape(view.Status)}</color></b>");

            var download = row.Download;
            if (download?.At is DateTime at)
            {
                string verb = download.Section switch
                {
                    DownloadsSection.InProgress => "Queued",
                    DownloadsSection.Failed => download.State == DownloadState.Cancelled ? "Cancelled" : "Tried",
                    _ => "Downloaded",
                };
                lines.Add($"{verb} {Date(at)}");
            }
            if (download?.Section == DownloadsSection.Failed && !string.IsNullOrEmpty(download.Error)) lines.Add(SongRow.Escape(download.Error));
            string bad = download?.Folder != null ? DownloadLibrary.CantPlayReason(download.Folder) : null;
            if (bad != null) lines.Add("YARG: " + SongRow.Escape(BadSongsFile.Short(bad)));
            if (row.Hidden != null) lines.Add($"Hidden {Date(row.Hidden.At)}");
            if (row.Removed != null)
            {
                lines.Add($"Removed {Date(row.Removed.At)}");
                if (row.Removed.Songs.Count > 1) lines.Add(SongRow.Escape(string.Join(", ", row.Removed.Songs.Take(6)) + (row.Removed.Songs.Count > 6 ? "..." : "")));
                lines.Add($"<size=80%><alpha=#99>{SongRow.Escape(row.Removed.StoredPath)}<alpha=#FF></size>");
            }

            var song = row.Song;
            if (song != null && row.Removed == null)
            {
                if (song.Kind == SongKind.Con) lines.Add("Rock Band CON" + (song.SubName.Length > 0 ? $"  ({SongRow.Escape(song.SubName)})" : ""));
                else if (song.Kind == SongKind.Sng) lines.Add(".sng file");
                if (view.HasVideo) lines.Add("Has a music video");
                else if (row.HasVideo == false) lines.Add(song.CanTakeVideo ? "No music video" : "No music video (chvideo can't add one)");
                var video = Choices.VideoFor(song.Key);
                if (video.Used.Length > 0) lines.Add($"<size=80%>Video: {SongRow.Escape(video.Used)}</size>");
                if (video.Rejected.Count > 0) lines.Add($"<size=80%>{video.Rejected.Count} video{(video.Rejected.Count == 1 ? "" : "s")} turned down</size>");
                lines.Add($"<size=80%><alpha=#99>{SongRow.Escape(song.Location)}<alpha=#FF></size>");
            }
            else if (song == null && download != null)
            {
                if (download.Section == DownloadsSection.Downloaded) lines.Add(view.HasVideo ? "Has a music video" : "No music video");
                string note = download.Item?.VideoNote;
                if (note != null && !(view.HasVideo && note == "Video added")) lines.Add(SongRow.Escape(note));
                if (download.Folder != null) lines.Add($"<size=80%><alpha=#99>{SongRow.Escape(download.Folder)}<alpha=#FF></size>");
            }
            return string.Join("\n", lines);
        }

        // ------------------------------------------------------------ actions

        public void OnLibraryRowClicked(LibraryRowType row)
        {
            if (CurrentSelection == row) OpenActions(row);
            else SetIndexTo(v => v == row);
        }

        /// <summary>The sidebar's button: the song's actions, as Green.</summary>
        private void RunPrimaryAction(LibraryRowType row) => OpenActions(row);

        /// <summary>Green: the selected song's actions.</summary>
        private void OpenActions(LibraryRowType row)
        {
            var actions = ActionsFor(row);
            if (actions.Count == 0) return;
            string title = row.Row.Title.Length > 0 ? row.Row.Title : "Song";
            _popup.Show(title, () => ActionsFor(row));
        }

        /// <summary>What can be done with a row, the main thing first.</summary>
        private IReadOnlyList<BrowserPopup.Item> ActionsFor(LibraryRowType view)
        {
            var row = view.Row;
            var items = new List<BrowserPopup.Item>();
            var download = row.Download;

            if (row.Removed != null)
            {
                var removed = row.Removed;
                items.Add(new BrowserPopup.Item("Put It Back", () => _ = LibraryActions.Restore(removed)));
                items.Add(new BrowserPopup.Item("Delete for Good...", () => Confirm("Delete for Good?",
                    $"{removed.Display} will be deleted, not moved: it can't be put back.",
                    "Delete It", () => _ = LibraryActions.DeleteForGood(new[] { removed })), close: false));
                items.Add(new BrowserPopup.Item("Open Removed Folder", () => OpenFolder(System.IO.Path.GetDirectoryName(removed.StoredPath))));
                return items;
            }

            if (download != null && download.Section == DownloadsSection.InProgress)
            {
                var item = download.Item;
                if (item != null && item.State is DownloadState.Queued or DownloadState.Downloading or DownloadState.Installing)
                    items.Add(new BrowserPopup.Item("Cancel Download", () => Services.Queue?.Cancel(item)));
                return items;
            }

            if (download != null && download.Section == DownloadsSection.Failed)
            {
                if (download.State == DownloadState.External)
                    items.Add(new BrowserPopup.Item("Open Download Link", () =>
                    {
                        string url = download.Item?.ExternalUrl ?? download.Song.ExternalUrl;
                        if (!string.IsNullOrEmpty(url)) Application.OpenURL(url);
                    }));
                else items.Add(new BrowserPopup.Item("Retry Download", () => Retry(download)));
                items.Add(new BrowserPopup.Item("Forget This Download", () =>
                {
                    Services.History.Forget(download.Key);
                    if (download.Item != null) Services.Queue?.ClearFinished();
                    Refresh(force: true);
                }));
                AddOtherCharts(items, download.Song);
                AddSongPage(items, download);
                return items;
            }

            var song = row.Song;
            // A download YARG can't play (no library song from it): fetching it again, or another chart, comes first.
            if (song == null && download != null && download.Section == DownloadsSection.Downloaded)
            {
                AddDownloadAgain(items, download.Song);
                AddOtherCharts(items, download.Song);
            }
            bool isHidden = row.View == LibraryView.Hidden || (row.Hidden != null && song != null);
            if (song != null && !isHidden)
                items.Add(new BrowserPopup.Item("Play", () => StartCoroutine(NextFrame(() => Play(song)))));
            if (isHidden)
            {
                var hidden = row.Hidden ?? Choices.Hidden.FirstOrDefault(h => h.Hash == song?.Hash);
                if (hidden != null) items.Add(new BrowserPopup.Item("Unhide", () => LibraryActions.Unhide(hidden)));
            }
            else if (song != null)
            {
                AddVideoActions(items, song, view.HasVideo);
                items.Add(new BrowserPopup.Item("Hide from Library", () => LibraryActions.Hide(song)));
            }

            if (song != null) AddRemove(items, song);
            else if (download?.Folder != null)
            {
                // A download YARG has no song from (it can't play it): removing it moves its folder away.
                var folderSong = new LibrarySong
                {
                    Artist = download.Song.Artist, Title = download.Song.Title, Charter = download.Song.Charter, Location = download.Folder,
                    Kind = SongKind.Folder,
                };
                items.Add(new BrowserPopup.Item("Remove Download", () => _ = LibraryActions.Remove(folderSong, new[] { folderSong })));
            }

            string folder = song != null
                ? (song.Kind == SongKind.Folder || song.Kind == SongKind.ExCon ? song.Location : System.IO.Path.GetDirectoryName(song.Location))
                : download?.Folder;
            if (folder != null) items.Add(new BrowserPopup.Item("Open Song Folder", () => OpenFolder(folder)));
            if (download != null && download.Section == DownloadsSection.Downloaded && song != null)
                AddDownloadAgain(items, download.Song);
            if (download != null) AddSongPage(items, download);
            return items;
        }

        /// <summary>Play: on to difficulty select, as from the music library.</summary>
        private static void Play(LibrarySong song)
        {
            try
            {
                if (Plugin.Hooks != null && !Plugin.Hooks.IsFeatureAvailable(HookTargets.PlaySong))
                {
                    Notify.Info("This YARG version can't start a song from here. Play it from Quickplay.");
                    return;
                }
                if (!YargProbe.Play(song))
                    Notify.Info($"{song.Display} isn't in YARG's song list right now (hidden, or changed since). Read the Library Again, or play it from Quickplay.");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Playing {song.Display} from the Library screen failed: {e}");
                Notify.Error("Couldn't start the song from here. Play it from Quickplay.");
            }
        }

        private void AddVideoActions(List<BrowserPopup.Item> items, LibrarySong song, bool hasVideo)
        {
            if (!song.CanTakeVideo) return;
            if (IsFindingVideo(song))
            {
                items.Add(new BrowserPopup.Item("Finding Video...", null));
                return;
            }
            if (hasVideo)
            {
                items.Add(new BrowserPopup.Item("Find Different Video", () => LibraryActions.FindDifferentVideo(song)));
                items.Add(new BrowserPopup.Item("Delete Video", () => _ = LibraryActions.DeleteVideo(song)));
            }
            else
            {
                items.Add(new BrowserPopup.Item("Find Video", () => _ = Plugin.FindVideoFor(song)));
            }
        }

        private void AddRemove(List<BrowserPopup.Item> items, LibrarySong song)
        {
            if (song.Kind == SongKind.Con)
            {
                var pack = _songs.Where(s => s.Kind == SongKind.Con && DownloadFolderRules.SamePath(s.Location, song.Location)).ToList();
                if (pack.Count > 1)
                {
                    items.Add(new BrowserPopup.Item("Remove Song...", () => Confirm("Remove Whole Pack?",
                        $"{System.IO.Path.GetFileName(song.Location)} is a CON holding {pack.Count} songs. Removing one removes them all.",
                        $"Remove All {pack.Count}", () => _ = LibraryActions.Remove(song, pack)), close: false));
                    return;
                }
            }
            items.Add(new BrowserPopup.Item("Remove Song", () => _ = LibraryActions.Remove(song, new[] { song })));
        }

        private static void AddSongPage(List<BrowserPopup.Item> items, DownloadEntry download)
        {
            var file = download.Song;
            if (file.DetailUrl.Length > 0)
                items.Add(new BrowserPopup.Item("Open Song Page",
                    () => Application.OpenURL(file.DetailUrl)));
        }

        /// <summary>A yes-or-no popup in place of the one open (or a new one).</summary>
        /// <summary>
        /// A yes-or-no popup in place of the one open (or a new one). The popup's header is one short line (about 24
        /// letters fit), so the details come in a toast beside it.
        /// </summary>
        private void Confirm(string header, string detail, string yes, Action action)
        {
            if (!string.IsNullOrEmpty(detail)) Notify.Info(detail);
            _popup.Show(header, () => new[]
            {
                new BrowserPopup.Item(yes, action),
                new BrowserPopup.Item("Cancel", () => { }),
            });
        }


        private void AddDownloadAgain(List<BrowserPopup.Item> items, Sources.SongFile song) =>
            items.Add(new BrowserPopup.Item("Download Again", () => DownloadAgain(song)));

        /// <summary>Find Other Charts: the browser, searching both stores for the same artist and title.</summary>
        private void AddOtherCharts(List<BrowserPopup.Item> items, Sources.SongFile song)
        {
            string search = StoreSearch.ForOtherCharts(song.Artist, song.Title);
            if (search.Length < 3) return;
            items.Add(new BrowserPopup.Item("Find Other Charts", () => StartCoroutine(NextFrame(() =>
            {
                SetLibraryMode(false, _view);
                SearchFor(search);
            }))));
        }

        /// <summary>
        /// Downloads a song again over its installed copy (a download YARG couldn't play may have been damaged on the way).
        /// A download from before the links were kept, from a store that needs one (Chorus Encore), can't be: the toast
        /// points to Find Other Charts, which lists the same chart too.
        /// </summary>
        internal static void DownloadAgain(Sources.SongFile song)
        {
            if (Services.Queue == null || Services.Root != DownloadFolder.Current)
            {
                Notify.Warning("The download folder isn't ready yet. Try again in a moment.");
                _ = Services.OpenFolderAsync(DownloadFolder.Current);
                return;
            }
            if (!InstallRecord.CanDownload(song))
            {
                Notify.Info($"This download of {song.Title} is from before its link was kept. Use Find Other Charts to download it from the store.");
                return;
            }
            Services.Queue.Enqueue(song, again: true);
            Notify.Info($"Downloading {song.Title} again.");
        }

        private void Retry(DownloadEntry entry)
        {
            if (Services.Queue == null || Services.Root != DownloadFolder.Current)
            {
                Notify.Warning("The download folder isn't ready yet. Try again in a moment.");
                _ = Services.OpenFolderAsync(DownloadFolder.Current);
                return;
            }
            if (entry.Item != null && entry.Item.State is DownloadState.Failed or DownloadState.Cancelled) Services.Queue.Retry(entry.Item);
            else Services.Queue.Enqueue(entry.Song);
            Refresh(force: false);
        }

        private static void OpenFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder) || !System.IO.Directory.Exists(folder))
            {
                Notify.Info("That folder isn't there any more.");
                return;
            }
            FileExplorerHelper.OpenFolder(folder);
        }

        /// <summary>Yellow: find the selected song's video, or a different one when it has one.</summary>
        private void VideoForSelected()
        {
            if (!(CurrentSelection is LibraryRowType view)) return;
            var song = view.Row.Removed == null ? view.Row.Song : null;
            if (song == null)
            {
                if (view.Row.Download?.Folder != null && view.Row.Download.Section == DownloadsSection.Downloaded)
                    Plugin.FindVideoFor(view.Row.Download.Folder, $"{view.Row.Download.Song.Artist} - {view.Row.Download.Song.Title}");
                else Notify.Info("Only songs in the library can get a music video.");
                return;
            }
            if (!song.CanTakeVideo)
            {
                Notify.Info($"{song.Display} is a .sng file: chvideo can't add a video to one.");
                return;
            }
            if (IsFindingVideo(song)) return;
            if (view.HasVideo)
            {
                _popup.Show("Video", () => new[]
                {
                    new BrowserPopup.Item("Find Different Video", () => LibraryActions.FindDifferentVideo(song)),
                    new BrowserPopup.Item("Delete Video", () => _ = LibraryActions.DeleteVideo(song)),
                    new BrowserPopup.Item("Keep It", () => { }),
                });
                return;
            }
            _ = Plugin.FindVideoFor(song);
        }

        // ------------------------------------------------------------ the list's options

        private IReadOnlyList<BrowserPopup.Item> LibraryOptionItems()
        {
            var items = new List<BrowserPopup.Item>
            {
                new BrowserPopup.Item("List: " + LibraryViews.Title(_view), OpenViewPopup, close: false),
            };
            if (_view == LibraryView.NoVideo && _rows.Count > 0)
            {
                var songs = _rows.Where(r => r.Song != null).Select(r => r.Song).ToList();
                items.Add(new BrowserPopup.Item("Find All Their Videos...", () => Confirm($"Find {songs.Count:N0} Videos?",
                    $"chvideo looks for {songs.Count:N0} music videos in the background, one at a time, about a minute each.",
                    "Find Them", () =>
                    {
                        if (Services.Videos == null) VideoToolsSetup.Offer(fromDownload: false);
                        else FindVideosFor(songs);
                    }), close: false));
            }
            if (_view == LibraryView.Downloaded || _view == LibraryView.InProgress)
                items.Add(new BrowserPopup.Item("Videos for Downloads", FindVideosForEarlierDownloads));
            if (_view == LibraryView.Failed && _rows.Count > 0)
            {
                items.Add(new BrowserPopup.Item("Clear Failed List", () =>
                {
                    Services.History.Clear();
                    Services.Queue?.ClearFinished();
                    Refresh(force: true);
                }));
            }
            if (_view == LibraryView.Removed && Choices.Removed.Count > 0)
            {
                var all = Choices.Removed;
                items.Add(new BrowserPopup.Item("Empty Removed Songs...", () => Confirm("Empty Removed Songs?",
                    $"All {all.Count} removed songs will be deleted for good: they can't be put back.",
                    "Delete Them All", () => _ = LibraryActions.DeleteForGood(all)), close: false));
            }
            if (_view == LibraryView.Hidden && Choices.Hidden.Count > 0)
            {
                items.Add(new BrowserPopup.Item("Unhide All", () =>
                {
                    foreach (var hidden in Choices.Hidden) Choices.Unhide(hidden.Hash);
                    DownloadLibrary.Resort();
                    Notify.Success("Every hidden song is back in your music library.");
                }));
            }
            AddVideoToolItems(items);
            items.Add(new BrowserPopup.Item("Read the Library Again", () =>
            {
                LibraryActions.VideosChanged();
                Services.Index?.Refresh();
                Refresh(force: true);
            }));
            string folder = DownloadFolder.Current;
            items.Add(new BrowserPopup.Item("Change Download Folder", () => StartCoroutine(NextFrame(() =>
                FileExplorerHelper.OpenChooseFolder(folder, FolderActions.Change)))));
            items.Add(new BrowserPopup.Item("Open Download Folder", FolderActions.Open));
            items.Add(new BrowserPopup.Item("Back to Song Browser", () => StartCoroutine(NextFrame(() => SetLibraryMode(false, _view)))));
            return items;
        }

        /// <summary>The download folder is changing and the old one has downloads: move them, or keep them where they are?</summary>
        internal void AskToMoveDownloads(string input, string target, string old, int count)
        {
            string plural = count == 1 ? "Download" : "Downloads";
            Notify.Info($"{old} has {count} {plural.ToLowerInvariant()}. Move them to {target}, or keep them where they are (new songs go to the new folder).");
            _popup.Show($"Move {count} {plural}?", () => new[]
            {
                new BrowserPopup.Item("Move Them", () => _ = FolderActions.Apply(input, old, move: true, keepOld: false)),
                new BrowserPopup.Item("Keep Them There", () => _ = FolderActions.Apply(input, old, move: false, keepOld: true)),
                new BrowserPopup.Item("Cancel", () => { }),
            });
        }

        // ------------------------------------------------------------ music video tools

        private static bool _pendingVideoSetup;

        /// <summary>Asks whether to set up the music video tools: on the page if it's showing, else opens it to ask there.</summary>
        /// <param name="question">Why it's asked, when there's a reason (a chvideo that can't skip); shown in a toast.</param>
        public static void AskVideoSetup(string question = null)
        {
            var page = FindAnyObjectByType<SongBrowserMenu>(FindObjectsInactive.Exclude);
            if (page != null && page.isActiveAndEnabled)
            {
                page.ShowVideoSetup(question);
                return;
            }
            _pendingVideoSetup = true;
            _pendingVideoQuestion = question;
            OpenLibrary(DefaultView());
        }

        private static string _pendingVideoQuestion;

        private void ShowVideoSetup() => ShowVideoSetup(null);

        private void ShowVideoSetup(string question)
        {
            if (VideoToolsSetup.Running)
            {
                Notify.Info("The music video tools are still being set up.");
                return;
            }
            Notify.Info(question ?? VideoToolsSetup.Question);
            _popup.Show(VideoToolsSetup.Header, () => new[]
            {
                new BrowserPopup.Item("Set Up", VideoToolsSetup.Start),
                new BrowserPopup.Item("Not Now", VideoToolsSetup.Decline),
            });
        }

        /// <summary>More Options' entries for the tools: set them up, or update them and the automatic updates.</summary>
        private void AddVideoToolItems(List<BrowserPopup.Item> items)
        {
            var tools = Services.Tools;
            if (VideoToolsSetup.Running)
            {
                items.Add(new BrowserPopup.Item("Setting Up Videos...", null));
                return;
            }
            if (tools.IsInstalled)
            {
                items.Add(new BrowserPopup.Item("Update Video Tools", VideoToolsSetup.Update));
                items.Add(new BrowserPopup.Item("Auto-Update Tools: " + (Plugin.UpdateVideoTools.Value ? "On" : "Off"),
                    () => Plugin.UpdateVideoTools.Value = !Plugin.UpdateVideoTools.Value, close: false));
                return;
            }
            items.Add(new BrowserPopup.Item(Services.Videos == null ? "Set Up Music Videos..." : "Set Up Video Tools...",
                ShowVideoSetup, close: false));
        }

        private static async void FindVideosFor(List<LibrarySong> songs)
        {
            Notify.Info($"Looking for music videos for {songs.Count:N0} songs in the background. This can take a long while.");
            int found = 0;
            foreach (var song in songs)
            {
                await Plugin.FindVideoFor(song, quiet: true);
                if (song.HasVideo() == true) found++;
            }
            Notify.Success($"Done looking for videos: {found} of {songs.Count} songs got one.");
        }
    }
}
