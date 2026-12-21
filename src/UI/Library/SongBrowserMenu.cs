using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Input;
using YARG.Helpers;
using YARG.Localization;
using YARG.Menu;
using YARG.Menu.Data;
using YARG.Menu.ListMenu;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Navigation;
using YARG.Menu.Overshell;
using YARG.Menu.Persistent;
using YargSongBrowser.Browse;
using YargSongBrowser.Downloads;
using YargSongBrowser.Game;
using YargSongBrowser.Manage;
using YargSongBrowser.Sources;
using Object = UnityEngine.Object;

namespace YargSongBrowser.UI.Library
{
    /// <summary>
    /// The Song Browser page, built from YARG's own music library page (nightly). The page is cloned, YARG's library
    /// logic (MusicLibraryMenu, Sidebar, SongSearchingField, the popup's logic, the filters page) is removed, and this
    /// component takes MusicLibraryMenu's place as a <c>ListMenu&lt;ViewType, SongView&gt;</c>: YARG's list scrolling,
    /// row pooling and <c>SongView</c> rows draw the plugin's rows (<see cref="SongRowType"/>, section headers and a
    /// "more" row). The sidebar is filled by <see cref="SidebarView"/>, the popups by <see cref="BrowserPopup"/>.
    ///
    /// Controls follow the library: Up/Down move, Left/Right jump a section, Green downloads, Red goes back, Blue opens
    /// Sort By (hold: the parts filter), Orange opens More Options (the browser's settings), Yellow switches Full Band
    /// and Full Band + Keys, and the search key focuses the search box.
    /// </summary>
    internal sealed partial class SongBrowserMenu : ListMenu<ViewType, SongView>
    {
        /// <summary>Not a real YARG menu; YargNetplay uses 4242.</summary>
        public const MenuManager.Menu MenuId = (MenuManager.Menu) 4361;

        /// <summary>Rhythmverse takes 3 to 5 seconds a page whatever its size, so pages stay small to show the first rows sooner.</summary>
        private const int PageSize = 25;
        /// <summary>The next page is requested when the selection comes this close to the end of the list.</summary>
        private const int LoadAheadRows = 8;
        private const float HoldSeconds = 0.4f;

        private static readonly AccessTools.FieldRef<MenuManager, Dictionary<MenuManager.Menu, MenuObject>> Menus =
            AccessTools.FieldRefAccess<MenuManager, Dictionary<MenuManager.Menu, MenuObject>>("_menus");

        protected override int ExtraListViewPadding => 15;

        private SidebarView _sidebar;
        private StatsColumn _stats;
        private readonly PreviewPlayer _preview = new PreviewPlayer();
        private static readonly AccessTools.FieldRef<ListMenu<ViewType, SongView>, List<SongView>> PooledRows =
            AccessTools.FieldRefAccess<ListMenu<ViewType, SongView>, List<SongView>>("_viewObjects");
        private BrowserPopup _popup;
        private TMP_InputField _searchField;
        private GameObject _searchFocusBorder;
        private Image _searchFocusBackground;
        private TextMeshProUGUI _sortHeaderText, _songCountText, _subHeader;
        private LayoutElement _helpBarSpacer;
        private string _pendingParts;
        private NavigationScheme _scheme;

        // The Library screen (SongBrowserMenu.Library.cs): the same page listing the downloads and YARG's whole library.
        private bool _downloads;
        private TextMeshProUGUI _title;

        private int _drawnVersion = -1;
        private int _drawnQuery;
        private string _lastSearchText = "";
        private float _nextRefresh;
        private bool _ready;

        private static BrowserServices Services => BrowserServices.Instance;
        private static StoreResults Results => Services.Results;

        // ------------------------------------------------------------ creation

        /// <summary>Called when the main menu starts (each time the menu scene loads). False if the page can't be built.</summary>
        public static bool Create(MenuManager manager)
        {
            var menus = Menus(manager);
            if (menus.ContainsKey(MenuId)) return true;
            if (!menus.TryGetValue(MenuManager.Menu.MusicLibrary, out var source))
            {
                Plugin.Log.LogWarning("YARG's music library page not found; the Song Browser page is off.");
                return false;
            }

            // The library page is inactive until opened, so the clone's components don't wake up while it's rebuilt.
            bool wasActive = source.gameObject.activeSelf;
            source.gameObject.SetActive(false);
            var go = Instantiate(source.gameObject, source.transform.parent);
            source.gameObject.SetActive(wasActive);
            go.SetActive(false);
            go.name = "SongBrowserMenu";
            try
            {
                var page = Build(go);
                AccessTools.Field(typeof(MenuObject), "<Menu>k__BackingField").SetValue(go.GetComponent<MenuObject>(), MenuId);
                menus[MenuId] = go.GetComponent<MenuObject>();
                Plugin.Log.LogInfo("Song Browser page built from the music library page.");
                return page != null;
            }
            catch
            {
                DestroyImmediate(go);
                throw;
            }
        }

        private static SongBrowserMenu Build(GameObject go)
        {
            var library = go.GetComponent<MusicLibraryMenu>() ?? throw new InvalidOperationException("MusicLibraryMenu not on the page");
            object Field(string name) => AccessTools.Field(typeof(MusicLibraryMenu), name)?.GetValue(library);
            var listFields = typeof(ListMenu<ViewType, SongView>);
            object ListField(string name) => AccessTools.Field(listFields, name).GetValue(library);

            var prefab = ListField("_viewObjectPrefab");
            var parent = ListField("_viewObjectParent");
            var scrollbar = ListField("_scrollbar");
            var sortHeader = Field("_sortInfoHeaderPrimaryText") as TextMeshProUGUI;
            var songCount = Field("_sortInfoHeaderSongCountText") as TextMeshProUGUI;
            var starCount = Field("_sortInfoHeaderStarCountText") as TextMeshProUGUI;
            var fullCombo = Field("_sortInfoHeaderFullComboContainer") as GameObject;
            var subHeader = Field("_subHeader") as TextMeshProUGUI;
            var helpBarSpacer = Field("_helpBarSpacer") as LayoutElement;
            var searching = Field("_searchField") as Component ?? throw new InvalidOperationException("search field not found");
            var sidebarComponent = Field("_sidebar") as Component ?? throw new InvalidOperationException("sidebar not found");
            var popupComponent = Field("_popupMenu") as Component ?? throw new InvalidOperationException("popup menu not found");

            // The row container can still hold the music library's own rows (YARG's library page builds them when it
            // first opens, and the copy takes them along). YARG's list positions the selected row from the heights of
            // everything in that container, so stale rows push ours off the screen and show the player's own songs.
            if (parent is Transform rows)
            {
                var stale = new List<GameObject>();
                foreach (Transform child in rows) stale.Add(child.gameObject);
                foreach (var row in stale) DestroyImmediate(row);
                if (stale.Count > 0) Plugin.Log.LogInfo($"Removed {stale.Count} music library rows from the copied page.");
            }

            // Ours replaces each of YARG's components; take what they point at first.
            var page = go.AddComponent<SongBrowserMenu>();
            AccessTools.Field(listFields, "_viewObjectPrefab").SetValue(page, prefab);
            AccessTools.Field(listFields, "_viewObjectParent").SetValue(page, parent);
            AccessTools.Field(listFields, "_scrollbar").SetValue(page, scrollbar);

            page._sortHeaderText = sortHeader;
            page._songCountText = songCount;
            page._helpBarSpacer = helpBarSpacer;
            if (starCount != null) starCount.transform.parent.gameObject.SetActive(false); // stars mean nothing before download
            if (fullCombo != null) fullCombo.SetActive(false);

            page._searchField = searching.GetComponent<TMP_InputField>();
            page._searchFocusBorder = AccessTools.Field(searching.GetType(), "_focusBorder")?.GetValue(searching) as GameObject;
            page._searchFocusBackground = AccessTools.Field(searching.GetType(), "_focusBackground")?.GetValue(searching) as Image;

            page._sidebar = new SidebarView(sidebarComponent, page.DownloadSelected);
            if (prefab is SongView rowPrefab) page._stats = new StatsColumn(rowPrefab);

            var popupObject = popupComponent.gameObject;
            var popup = popupObject.AddComponent<BrowserPopup>();
            popup.TakeFieldsFrom(popupComponent);
            page._popup = popup;

            // Clicks wired in the editor point at the library components removed below. Clear them all, except inside the
            // green button, which runs its own handler from the entry the sidebar gives it.
            var playButton = AccessTools.Field(sidebarComponent.GetType(), "_playButton")?.GetValue(sidebarComponent) as Component;
            foreach (var button in go.GetComponentsInChildren<Button>(true))
            {
                if (playButton != null && button.transform.IsChildOf(playButton.transform)) continue;
                button.onClick = new Button.ButtonClickedEvent();
            }

            DestroyImmediate(library);
            DestroyImmediate(sidebarComponent);
            DestroyImmediate(searching);
            DestroyImmediate(popupComponent);
            var filters = go.transform.Find("FiltersMenu");
            if (filters != null) DestroyImmediate(filters.gameObject);
            foreach (var localize in go.GetComponentsInChildren<LocalizeText>(true)) DestroyImmediate(localize);

            // Header: "SONG BROWSER" under the source's name, where the library has "MUSIC LIBRARY" under "QUICKPLAY".
            page._subHeader = subHeader;
            if (subHeader != null) subHeader.text = Services.BrowseStore.Name;
            var title = subHeader != null ? subHeader.transform.parent.Find("Header")?.GetComponent<TextMeshProUGUI>() : null;
            if (title != null) title.text = "Song Browser";
            page._title = title;
            var back = go.GetComponentsInChildren<Button>(true).FirstOrDefault(b => b.name == "Button" && b.transform.parent.name == "Header");
            if (back != null)
            {
                back.onClick = new Button.ButtonClickedEvent();
                back.onClick.AddListener(page.BackOrClearSearch);
            }

            var field = page._searchField;
            field.onValueChanged = new TMP_InputField.OnChangeEvent();
            field.onEndEdit = new TMP_InputField.SubmitEvent();
            field.onSubmit = new TMP_InputField.SubmitEvent();
            field.onSelect = new TMP_InputField.SelectionEvent();
            field.onDeselect = new TMP_InputField.SelectionEvent();
            field.text = "";
            field.onEndEdit.AddListener(page.OnSearchEdited);
            if (field.placeholder is TMP_Text placeholder) placeholder.text = "Search all stores...";

            page.WireSortBar(sortHeader); // after the stale clicks above are cleared
            page._ready = true;
            return page;
        }

        // ------------------------------------------------------------ lifecycle

        protected override void Awake()
        {
            if (!_ready) return; // added before the fields were set; Build sets them before the page is ever shown
            base.Awake();
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            // As the library does: keep the list's last row above the help bar and the players' join strip.
            try
            {
                if (_helpBarSpacer != null && HelpBar.Instance != null)
                    _helpBarSpacer.preferredHeight = ((RectTransform) HelpBar.Instance.transform).rect.height + OvershellStrip.JOIN_STRIP_HEIGHT;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Couldn't size the list above the help bar: {e.Message}");
            }
            TakeOpenRequest();
            bool searchNow = TakeOpenSearch();
            ApplyModeLook();
            Results.HideCons = Plugin.HideCons.Value;
            Results.Exclude = HiddenBecauseInLibrary;
            _ = RefreshLibrary();
            _ = Services.OpenFolderAsync(DownloadFolder.Current);
            if (searchNow || (!Results.Started && !_downloads)) Search();
            _drawnVersion = -1;
            SetNavigationScheme();
            Refresh(force: true);
            if (_pendingVideoSetup)
            {
                _pendingVideoSetup = false;
                string question = _pendingVideoQuestion;
                _pendingVideoQuestion = null;
                StartCoroutine(NextFrame(() => ShowVideoSetup(question)));
            }
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            if (_scheme != null) Navigator.Instance?.RemoveScheme(_scheme);
            _scheme = null;
            _downloads = false;
            _rowsShape = null;
            _sidebar?.ShowDetails(null);
            _sidebar?.Release();
            _preview.Stop();
            if (_popup != null && _popup.IsOpen) _popup.Close();
        }

        /// <summary>After YARG's list has placed its rows this frame: bring each row's thanks and downloads column up to date.</summary>
        private void LateUpdate()
        {
            if (_stats == null) return;
            try
            {
                _stats.Sync(PooledRows(this), CurrentSelection);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Thanks and downloads column off: {e.Message}");
                _stats = null;
            }
        }

        private void Update()
        {
            UpdateSearchFocus();
            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.25f;
            try
            {
                _ = RefreshLibrary(); // cheap unless YARG rescanned since
                Refresh(force: false);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Song Browser page update failed: {e}");
                _nextRefresh = Time.unscaledTime + 5f;
            }
        }

        private void SetNavigationScheme()
        {
            if (_downloads)
            {
                SetLibraryScheme();
                return;
            }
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
                new NavigationScheme.Entry(MenuAction.Yellow, "Enum.SortAttribute.Keys", ToggleKeys),
                new NavigationScheme.Entry(MenuAction.Blue, "Menu.MusicLibrary.SortAndFilter", OpenSortPopup,
                    onHoldHandler: OpenPartsPopup, holdSeconds: HoldSeconds),
                new NavigationScheme.Entry(MenuAction.Orange, "Menu.MusicLibrary.MoreOptions", OpenMoreOptions),
                new NavigationScheme.Entry(MenuAction.Search, "Menu.MusicLibrary.Search", FocusSearch, hide: true),
            };
            if (_scheme != null) Navigator.Instance.RemoveScheme(_scheme);
            _scheme = new NavigationScheme(entries, false);
            _ = Navigator.Instance.PushScheme(_scheme);
        }

        /// <summary>Red: clears an active search first (back to browsing), as a guitar can't reach the search box's own clear.</summary>
        private void BackOrClearSearch()
        {
            if (_downloads)
            {
                LibraryBack();
                return;
            }
            if (_backToQuickplay)
            {
                MenuManager.Instance.PopMenu();
                return;
            }
            if (_searchField != null && (_searchField.text.Length > 0 || _lastSearchText.Length > 0))
            {
                _searchField.text = "";
                Search();
                return;
            }
            MenuManager.Instance.PopMenu();
        }

        // ------------------------------------------------------------ list

        protected override List<ViewType> CreateViewList()
        {
            var list = new List<ViewType>();
            if (!_ready) return list;
            if (_downloads) return LibraryViewRows();
            // A search lists every store's songs together; the store's icon is at the right of each row (Crono141, 2026-12-20).
            var sort = Results.Query?.Sort ?? Plugin.BrowseSort.Value;
            string section = null;
            foreach (var song in Results.Visible)
            {
                string next = Sections.For(song, sort);
                if (next != null && !Sections.Same(next, section))
                {
                    list.Add(new SectionRowType(next));
                    section = next;
                }
                list.Add(new SongRowType(this, song));
            }
            list.Add(new MoreRowType(this));
            return list;
        }

        private void Refresh(bool force)
        {
            if (_downloads)
            {
                RefreshLibraryScreen(force);
                return;
            }
            if (force || Results.Version != _drawnVersion)
            {
                Redraw();
                _drawnVersion = Results.Version;
            }
            else if (Services.DownloadsRunning)
            {
                RefreshViewsObjects(); // progress on the rows
            }
            UpdateHeader();
            UpdateSidebar();
        }

        /// <summary>
        /// Rebuilds the rows. A new search starts at its first song. When a page is appended while "More songs..." is
        /// selected, the selection moves to the first new song (staying on the "more" row would load page after page);
        /// otherwise it stays on the same song if that's still listed.
        /// </summary>
        private void Redraw()
        {
            bool hadRows = ViewList != null && ViewList.Count > 0;
            string selected = hadRows ? CurrentSelection?.StableId : null;
            bool wasOnMore = hadRows && CurrentSelection is MoreRowType;
            int oldIndex = hadRows ? SelectedIndex : 0;
            int query = Results.SearchNumber;
            bool newSearch = query != _drawnQuery;
            _drawnQuery = query;

            RequestViewListUpdate();
            if (newSearch || !hadRows) SetIndexTo(v => v.IsSelectable);
            else if (wasOnMore) SetIndexTo(v => v.IsSelectable, Math.Min(oldIndex, ViewList.Count - 1));
            else if (selected != null) SetIndexTo(v => v.StableId == selected);
        }

        protected override void OnSelectedIndexChanged()
        {
            base.OnSelectedIndexChanged();
            UpdateSidebar();
            if (_downloads) return;
            // Coming near the end of what's loaded asks each store with more for its next page (one request each, never more).
            if (ViewList != null && SelectedIndex >= ViewList.Count - LoadAheadRows && Results.HasMore && !Results.Loading)
                _ = Results.LoadMoreAsync();
        }

        private void UpdateHeader()
        {
            var query = Results.Query;
            var sort = query?.Sort ?? Plugin.BrowseSort.Value;
            string sortName = BrowseOptions.Sorts[BrowseOptions.SortIndex(sort)].Label.ToUpperInvariant();
            if (query != null && query.IsDescending != SongSorts.DefaultDescending(sort))
                sortName += "  " + BrowseOptions.Direction(sort, query.IsDescending).ToUpperInvariant();
            string store = Results.Searching ? "All Stores" : Services.BrowseStore.Name;
            if (_subHeader != null && _subHeader.text != store) _subHeader.text = store;
            string parts = BrowseOptions.PartsLabel(Plugin.BrowseParts.Value);
            // Links make each half clickable with the mouse (HeaderLinks): the sort opens Sort By, the parts the selector.
            string text = "<link=\"sort\">" + TextColorer.StyleString("SORTED BY ", MenuData.Colors.HeaderTertiary, 600)
                          + TextColorer.StyleString(sortName, MenuData.Colors.HeaderSecondary, 600) + "</link>"
                          + "   <link=\"parts\">" + TextColorer.StyleString(parts.ToUpperInvariant(), MenuData.Colors.HeaderTertiary, 500) + "</link>";
            if (_sortHeaderText != null && _sortHeaderText.text != text) _sortHeaderText.text = text;

            long total = Results.TotalFiltered;
            string count = TextColorer.StyleString($"{total:N0}", MenuData.Colors.HeaderSecondary, 500) + " "
                           + TextColorer.StyleString(total == 1 ? "SONG" : "SONGS", MenuData.Colors.HeaderTertiary, 600);
            if (Results.HiddenCount > 0)
                count += TextColorer.StyleString($"   {Results.HiddenCount} CONS HIDDEN", MenuData.Colors.HeaderTertiary, 500);
            if (Results.StoreOnlyCount > 0)
                count += TextColorer.StyleString($"   {Results.StoreOnlyCount} STORE-ONLY HIDDEN", MenuData.Colors.HeaderTertiary, 500);
            if (Results.ExcludedCount > 0)
                count += TextColorer.StyleString($"   {Results.ExcludedCount} IN LIBRARY HIDDEN", MenuData.Colors.HeaderTertiary, 500);
            if (_songCountText != null && _songCountText.text != count) _songCountText.text = count;
        }

        private void UpdateSidebar()
        {
            if (_sidebar == null) return;
            if (_downloads)
            {
                UpdateLibrarySidebar();
                return;
            }
            var song = (CurrentSelection as SongRowType)?.Song;
            _sidebar.Show(song);
            _sidebar.ShowDetails(null);
            _preview.Select(song);
            if (song == null) return;
            var action = ActionFor(song, out var item);
            switch (action)
            {
                case RowAction.Busy:
                    _sidebar.SetButton(item?.State == DownloadState.Downloading ? "Downloading " + SongRow.Status(action, item) : SongRow.Status(action, item), false);
                    break;
                case RowAction.Installed:
                    _sidebar.SetButton("In Library", false);
                    break;
                case RowAction.CantPlay:
                    _sidebar.SetButton("Can't Play...", true); // its choices: download again, other charts, remove
                    break;
                case RowAction.Update:
                    _sidebar.SetButton("Update Song", true);
                    break;
                case RowAction.Retry:
                    _sidebar.SetButton("Retry Download", true);
                    break;
                case RowAction.OpenExternal:
                    _sidebar.SetButton("Open Download Link", true);
                    break;
                default:
                    _sidebar.SetButton("Download Song", true);
                    break;
            }
        }

        private void PreviousSection() => JumpSection(-1);
        private void NextSection() => JumpSection(1);

        /// <summary>
        /// Right: the first song of the next section. Left: the first song of this section, or of the one before when
        /// already there. Without sections, the start or end of the list.
        /// </summary>
        private void JumpSection(int direction)
        {
            if (ViewList == null || ViewList.Count == 0) return;
            int current = SelectedIndex;
            if (direction > 0)
            {
                for (int i = current + 1; i < ViewList.Count; i++)
                {
                    if (ViewList[i] is SectionRowType) { SelectedIndex = Math.Min(i + 1, ViewList.Count - 1); return; }
                }
                SelectedIndex = ViewList.Count - 1;
                return;
            }

            int header = LastHeaderBefore(current);
            if (header >= 0 && current > header + 1) { SelectedIndex = header + 1; return; }
            int previous = header > 0 ? LastHeaderBefore(header) : -1;
            SelectedIndex = previous >= 0 ? previous + 1 : 0;
        }

        private int LastHeaderBefore(int index)
        {
            for (int i = index - 1; i >= 0; i--)
                if (ViewList[i] is SectionRowType) return i;
            return -1;
        }

        // ------------------------------------------------------------ rows

        /// <summary>The download state shown after the artist; empty when there's nothing to say.</summary>
        public string RowStatus(SongFile song)
        {
            var action = ActionFor(song, out var item);
            string text = SongRow.Status(action, item);
            string color = action switch
            {
                RowAction.Installed => SongRow.Good,
                RowAction.Retry => SongRow.Bad,
                RowAction.CantPlay => SongRow.Bad,
                RowAction.Busy => SongRow.Muted,
                RowAction.Update => SongRow.Warn,
                RowAction.OpenExternal => SongRow.Muted,
                RowAction.OtherChartInLibrary => SongRow.Muted,
                _ => null,
            };
            string con = song.IsCon == true ? $"<color={SongRow.Warn}><size=70%>RB CON</size></color>  " : "";
            if (action == RowAction.Download) return con.TrimEnd();
            return $"{con}<color={color}><size=80%>{text}</size></color>";
        }

        public string MoreRowText()
        {
            if (Results.Loading) return "Loading...";
            if (Results.Error != null) return SongRow.Escape(Results.Error) + "  (Confirm to try again)";
            if (Results.HasMore) return "More songs...";
            if (Results.Visible.Count == 0)
                return Results.HiddenCount > 0 ? "Only Rock Band CONs found; they're hidden (More Options)." : "No songs found.";
            return "End of results";
        }

        public void OnRowClicked(SongRowType row)
        {
            if (CurrentSelection == row) Act(row.Song);
            else SetIndexTo(v => v == row);
        }

        public void OnMoreClicked()
        {
            if (Results.Error != null) _ = Results.RetryAsync();
            else if (Results.HasMore) _ = Results.LoadMoreAsync();
        }

        private void ConfirmSelected() => CurrentSelection?.PrimaryButtonClick();

        private void DownloadSelected()
        {
            if (CurrentSelection is SongRowType row) Act(row.Song);
            else if (CurrentSelection is LibraryRowType libraryRow) RunPrimaryAction(libraryRow);
        }

        private static RowAction ActionFor(SongFile song, out DownloadItem item)
        {
            item = Services.Queue?.Find(song);
            var installed = Services.Index?.Find(song);
            bool cantPlay = installed != null && DownloadLibrary.CantPlayReason(installed.Folder) != null;
            return SongRow.Action(song, item, installed, Services.Library.Find(song), cantPlay);
        }

        /// <summary>Songs the player's YARG library already has (any chart of them), when they've chosen to hide those.</summary>
        private static bool HiddenBecauseInLibrary(SongFile song) =>
            Plugin.HideInLibrary.Value && Services.Library.Find(song) != LibraryState.None;

        /// <summary>Re-reads YARG's library when it changed (a rescan), then re-marks and re-filters the list.</summary>
        private async System.Threading.Tasks.Task RefreshLibrary()
        {
            try
            {
                if (!await Services.RefreshLibraryAsync() || this == null) return;
                Results.Refilter();
                RefreshViewsObjects();
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Marking songs you have failed: {e.Message}");
            }
        }

        private void Act(SongFile song)
        {
            var action = ActionFor(song, out var item);
            switch (action)
            {
                case RowAction.Download:
                case RowAction.OtherChartInLibrary:
                case RowAction.Update:
                    if (Services.Queue == null || Services.Root != DownloadFolder.Current)
                    {
                        Notify.Warning("The download folder isn't ready yet. Try again in a moment.");
                        _ = Services.OpenFolderAsync(DownloadFolder.Current);
                        return;
                    }
                    Services.Queue.Enqueue(song);
                    break;
                case RowAction.Retry:
                    Services.Queue?.Retry(item);
                    break;
                case RowAction.OpenExternal:
                    string url = item?.ExternalUrl ?? song.ExternalUrl;
                    if (!string.IsNullOrEmpty(url)) Application.OpenURL(url);
                    break;
                case RowAction.Installed:
                    Notify.Info($"{song.Title} is already in your library.");
                    break;
                case RowAction.CantPlay:
                    OpenCantPlay(song);
                    break;
            }
            RefreshViewsObjects();
        }

        /// <summary>
        /// A download YARG can't play: why (in a toast), and what can be done. The file itself may be the trouble (Crono141's
        /// "Knights of Cydonia": YARG's scanner rejects that chart's notes.mid), so another chart of the song is offered too.
        /// </summary>
        private void OpenCantPlay(SongFile song)
        {
            var installed = Services.Index?.Find(song);
            string folder = installed?.Folder;
            Notify.Warning($"YARG can't play this download of {song.Title}: {Downloads.BadSongsFile.Short(folder != null ? DownloadLibrary.CantPlayReason(folder) : null)}.");
            string search = StoreSearch.ForOtherCharts(song.Artist, song.Title);
            _popup.Show("Can't Play", () =>
            {
                var items = new List<BrowserPopup.Item> { new BrowserPopup.Item("Download Again", () => DownloadAgain(song)) };
                if (search.Length >= 3) items.Add(new BrowserPopup.Item("Find Other Charts", () => SearchFor(search)));
                if (folder != null)
                {
                    var folderSong = new LibrarySong
                    {
                        Artist = song.Artist, Title = song.Title, Charter = song.Charter, Location = folder, Kind = SongKind.Folder,
                    };
                    items.Add(new BrowserPopup.Item("Remove Download", () => _ = LibraryActions.Remove(folderSong, new[] { folderSong })));
                }
                items.Add(new BrowserPopup.Item("Cancel", () => { }));
                return items;
            });
        }

        // ------------------------------------------------------------ search and filters

        private void Search()
        {
            if (_downloads) return; // the Library screen's box searches its list (SearchLibrary)
            string text = _searchField != null ? _searchField.text.Trim() : "";
            if (text.Length > 0 && text.Length < 3)
            {
                Notify.Info("Type at least 3 letters to search, or clear the search to browse.");
                return;
            }
            _lastSearchText = text;
            // A sort the store can't browse by (Most Thanked anywhere, all but Date Added on Chorus Encore) is used as
            // the nearest it can do, and stays chosen for the next search.
            _ = Results.Start(text, Services.BrowseStore, Services.Sources.All, store =>
                BrowseOptions.Query(text, Plugin.BrowseSort.Value, Plugin.BrowseParts.Value, BrowseOptions.PageSizeFor(text, PageSize),
                    Plugin.BrowseReverse.Value, store));
        }

        private void OnSearchEdited(string text)
        {
            if (_downloads)
            {
                SearchLibrary(text);
                return;
            }
            if (text.Trim() != _lastSearchText) Search();
        }

        private void FocusSearch()
        {
            if (_searchField == null) return;
            _searchField.Select();
            _searchField.ActivateInputField();
        }

        /// <summary>The library's focus look on the search box: its border and the dimmed page behind it.</summary>
        private void UpdateSearchFocus()
        {
            if (_searchField == null) return;
            bool focused = _searchField.isFocused;
            if (_searchFocusBorder != null && _searchFocusBorder.activeSelf != focused) _searchFocusBorder.SetActive(focused);
            if (_searchFocusBackground != null && _searchFocusBackground.enabled != focused) _searchFocusBackground.enabled = focused;
        }

        private void ToggleKeys()
        {
            Plugin.BrowseParts.Value = BrowseOptions.ToggleKeys(Plugin.BrowseParts.Value);
            Notify.Info(BrowseOptions.PartsLabel(Plugin.BrowseParts.Value));
            Search();
        }

        private void OpenSortPopup() => _popup.Show("Sort By...", () =>
        {
            bool searching = _lastSearchText.Length > 0;
            var store = Services.BrowseStore;
            var sort = BrowseOptions.EffectiveSort(Plugin.BrowseSort.Value, searching, store);
            var items = BrowseOptions.Sorts
                .Where(s => BrowseOptions.SortAvailable(s.Sort, searching, store))
                .Select(s => new BrowserPopup.Item(s.Label, () => { Plugin.BrowseSort.Value = s.Sort; Search(); }, s.Sort == sort))
                .ToList();
            if (BrowseOptions.ReverseAvailable(sort, searching, store))
            {
                bool descending = SongSorts.DefaultDescending(sort) != Plugin.BrowseReverse.Value;
                items.Add(new BrowserPopup.Item($"Order: {BrowseOptions.Direction(sort, descending)}", ToggleReverse));
            }
            if (!searching && !store.CanBrowseBy(SongSort.Title, false))
                items.Add(new BrowserPopup.Item("Newest Only: Search", () => { }, close: false));
            return items;
        });

        /// <summary>The sort bar's arrows, or Reverse Order in Sort By: runs the sort the other way.</summary>
        private void ToggleReverse()
        {
            Plugin.BrowseReverse.Value = !Plugin.BrowseReverse.Value;
            Search();
        }

        /// <summary>
        /// Mouse controls on the sort bar, as Crono141 asked: clicking "SORTED BY ..." opens Sort By, the parts label opens
        /// the parts selector, the up/down arrows on the left reverse the order.
        /// </summary>
        private void WireSortBar(TextMeshProUGUI sortHeader)
        {
            if (sortHeader == null) return;
            try
            {
                var links = sortHeader.gameObject.AddComponent<HeaderLinks>();
                links.Text = sortHeader;
                links.Clicked = id =>
                {
                    if (id == "parts") OpenPartsPopup();
                    else OpenSortPopup();
                };
                sortHeader.raycastTarget = true;

                // The arrows: the bar's icon (Status Subheader/Icon Background/Icon), whose click reverses the sort.
                var bar = sortHeader.transform;
                while (bar != null && bar.name != "Status Subheader") bar = bar.parent;
                var arrows = bar != null ? bar.Find("Icon Background/Icon")?.GetComponent<Button>() : null;
                if (arrows != null) arrows.onClick.AddListener(ToggleReverse);
                else Plugin.Log.LogWarning("Sort bar arrows not found; reverse the order from Sort By instead.");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Sort bar mouse controls off: {e.Message}");
            }
        }

        /// <summary>
        /// Parts: each part toggles on or off (marked when on); Apply, or Back, searches with the new set. Nothing is
        /// searched while toggling, so several parts can be changed for one request.
        /// </summary>
        private void OpenPartsPopup()
        {
            _pendingParts = BrowseOptions.FormatParts(BrowseOptions.ParseParts(Plugin.BrowseParts.Value));
            _popup.Show("Parts", PartsItems, onBack: ApplyParts);
        }

        private IReadOnlyList<BrowserPopup.Item> PartsItems()
        {
            var chosen = BrowseOptions.ParseParts(_pendingParts);
            var items = BrowseOptions.Parts.Select(p => new BrowserPopup.Item(p.Label,
                () => _pendingParts = BrowseOptions.TogglePart(_pendingParts, p.Code), chosen.Contains(p.Code), close: false)).ToList();
            items.Add(new BrowserPopup.Item($"Apply: {BrowseOptions.PartsShort(_pendingParts)}", ApplyParts));
            return items;
        }

        private void ApplyParts()
        {
            if (_pendingParts == null) return;
            string parts = _pendingParts;
            _pendingParts = null;
            if (parts == BrowseOptions.FormatParts(BrowseOptions.ParseParts(Plugin.BrowseParts.Value))) return;
            Plugin.BrowseParts.Value = parts;
            Search();
        }

        private void OpenMoreOptions()
        {
            if (_downloads) _popup.Show("More Options", LibraryOptionItems);
            else _popup.Show("More Options", MoreOptionItems);
        }

        /// <summary>Browse Store: the store listed when there's no search text. Searches always ask every store.</summary>
        private void OpenStorePopup() => _popup.Show("Browse Store", () => Services.Sources.All
            .Select(s => new BrowserPopup.Item(s.Name, () =>
            {
                if (Plugin.BrowseStore.Value == s.Id) return;
                Plugin.BrowseStore.Value = s.Id;
                if (_lastSearchText.Length == 0) Search();
            }, s.Id == Services.BrowseStore.Id))
            .ToList());

        private static System.Collections.IEnumerator NextFrame(Action action)
        {
            yield return null;
            action();
        }

        private IReadOnlyList<BrowserPopup.Item> MoreOptionItems()
        {
            var items = new List<BrowserPopup.Item>();
            // Opened a frame later: switching modes while the popup still holds the help bar would upset its scheme.
            items.Add(new BrowserPopup.Item("Library", () => StartCoroutine(NextFrame(() => SetLibraryMode(true, DefaultView())))));
            var song = (CurrentSelection as SongRowType)?.Song;
            if (song != null)
            {
                var action = ActionFor(song, out var item);
                if (action == RowAction.Busy && item != null)
                    items.Add(new BrowserPopup.Item("Cancel Download", () => Services.Queue?.Cancel(item)));
                if (action is RowAction.Installed or RowAction.CantPlay)
                    items.Add(new BrowserPopup.Item("Download Again", () => DownloadAgain(song)));
                if (song.DetailUrl.Length > 0)
                    items.Add(new BrowserPopup.Item("Open Song Page",
                        () => Application.OpenURL(song.DetailUrl)));
            }

            items.Add(new BrowserPopup.Item("Store: " + Services.BrowseStore.Name, OpenStorePopup, close: false));
            items.Add(new BrowserPopup.Item("Parts: " + BrowseOptions.PartsShort(Plugin.BrowseParts.Value), OpenPartsPopup, close: false));
            items.Add(new BrowserPopup.Item("Song Previews: " + (Plugin.Previews.Value ? "On" : "Off"), () =>
            {
                Plugin.Previews.Value = !Plugin.Previews.Value;
                _preview.Stop();
                if (Plugin.Previews.Value) _preview.Select((CurrentSelection as SongRowType)?.Song);
            }, close: false));
            items.Add(new BrowserPopup.Item("Hide Owned Songs: " + (Plugin.HideInLibrary.Value ? "On" : "Off"), () =>
            {
                Plugin.HideInLibrary.Value = !Plugin.HideInLibrary.Value;
                Results.Refilter();
            }, close: false));
            items.Add(new BrowserPopup.Item("Encore Videos: " + (Plugin.VideoBackgrounds.Value ? "On" : "Off"), () =>
            {
                Plugin.VideoBackgrounds.Value = !Plugin.VideoBackgrounds.Value;
                Notify.Info(Plugin.VideoBackgrounds.Value
                    ? "Chorus Encore charts download with their video backgrounds."
                    : "Chorus Encore charts download without their video backgrounds (much smaller).");
            }, close: false));
            bool chvideo = BrowserServices.Instance.Videos != null;
            items.Add(new BrowserPopup.Item("Music Videos: " + (!chvideo ? "Not Set Up" : Plugin.FindVideos.Value ? "On" : "Off"), () =>
            {
                if (!chvideo)
                {
                    StartCoroutine(NextFrame(() => VideoToolsSetup.Offer(fromDownload: false)));
                    return;
                }
                Plugin.FindVideos.Value = !Plugin.FindVideos.Value;
                Notify.Info(Plugin.FindVideos.Value
                    ? "Each download without a video gets its music video from YouTube, synced by chvideo."
                    : "Downloads won't get music videos.");
            }, close: false));
            if (chvideo && Plugin.FindVideos.Value)
            {
                items.Add(new BrowserPopup.Item("Accept Fan Uploads: " + (Plugin.VideoFanUploads.Value ? "On" : "Off"), () =>
                {
                    Plugin.VideoFanUploads.Value = !Plugin.VideoFanUploads.Value;
                }, close: false));
                items.Add(new BrowserPopup.Item("Video Quality: " + VideoHeightLabel(Plugin.VideoMinHeight.Value), () =>
                {
                    Plugin.VideoMinHeight.Value = NextVideoHeight(Plugin.VideoMinHeight.Value);
                }, close: false));
                items.Add(new BrowserPopup.Item("Videos for Downloads", FindVideosForEarlierDownloads));
            }
            AddVideoToolItems(items);
            items.Add(new BrowserPopup.Item("Hide Rock Band CONs: " + (Plugin.HideCons.Value ? "On" : "Off"), () =>
            {
                Plugin.HideCons.Value = !Plugin.HideCons.Value;
                Results.HideCons = Plugin.HideCons.Value;
            }, close: false));

            string folder = DownloadFolder.Current;
            // The picker opens a frame after the popup has closed, so the two never hold input at the same time.
            items.Add(new BrowserPopup.Item("Change Download Folder", () => StartCoroutine(NextFrame(() =>
                FileExplorerHelper.OpenChooseFolder(folder, FolderActions.Change)))));
            if (!DownloadFolder.InYargSongFolders(folder))
                items.Add(new BrowserPopup.Item("Add Folder to Library", () => FolderActions.Change(folder)));
            items.Add(new BrowserPopup.Item("Open Download Folder", FolderActions.Open));
            return items;
        }

        private static readonly int[] VideoHeights = { 0, 480, 720, 1080 };

        private static string VideoHeightLabel(int height) => height <= 0 ? "Any" : height + "p";

        private static int NextVideoHeight(int height)
        {
            int index = Array.IndexOf(VideoHeights, height);
            return VideoHeights[(index + 1) % VideoHeights.Length];
        }

        // Songs downloaded before videos were found (or while chvideo wasn't installed): every unpacked chart in the
        // download folder without a video, read off the main thread, then queued one by one.
        private static async void FindVideosForEarlierDownloads()
        {
            string root = DownloadFolder.Current;
            var folders = await System.Threading.Tasks.Task.Run(() =>
                System.IO.Directory.Exists(root)
                    ? System.IO.Directory.EnumerateDirectories(root)
                        .Where(f => !System.IO.Path.GetFileName(f).StartsWith("."))
                        .Where(YargSongBrowser.Downloads.SongVideos.MayNeedVideo)
                        .ToList()
                    : new System.Collections.Generic.List<string>());
            if (folders.Count == 0)
            {
                Notify.Info("Every download that can take a video has one.");
                return;
            }
            foreach (string folder in folders) Plugin.FindVideoFor(folder, System.IO.Path.GetFileName(folder), quiet: true);
            Notify.Info($"Looking for music videos for {folders.Count} downloads in the background. This can take a while.");
        }
    }

    /// <summary>The download folder actions shared by the page's popups.</summary>
    internal static class FolderActions
    {
        private static bool _busy;

        public static void Open()
        {
            string folder = DownloadFolder.Current;
            if (!System.IO.Directory.Exists(folder))
            {
                Notify.Info("The download folder doesn't exist yet. It's created with the first download.");
                return;
            }
            FileExplorerHelper.OpenFolder(folder);
        }

        /// <summary>
        /// Makes <paramref name="input"/> the download folder. If the old folder has downloads, the page asks first whether
        /// to move them (Crono141, 2026-12-21): Move takes them along and drops the old folder from YARG's song folders
        /// once it's empty; Keep leaves them (and the old folder in YARG's song folders), and new songs go to the new one.
        /// </summary>
        public static async void Change(string input)
        {
            if (_busy || string.IsNullOrWhiteSpace(input)) return;
            if (BrowserServices.Instance.DownloadsRunning)
            {
                Notify.Warning("Wait for the downloads to finish before changing the download folder.");
                return;
            }
            string old = DownloadFolder.Current;
            string target = DownloadFolderRules.Normalize(input, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            int downloads = 0;
            // One folder inside the other: moving would put the songs inside themselves, or nowhere new.
            if (target != null && !DownloadFolderRules.IsSameOrInside(target, old) && !DownloadFolderRules.IsSameOrInside(old, target))
            {
                try { downloads = await System.Threading.Tasks.Task.Run(() => LibraryFiles.DownloadsIn(old).Count); }
                catch (Exception) { downloads = 0; }
            }
            var page = UnityEngine.Object.FindAnyObjectByType<SongBrowserMenu>(FindObjectsInactive.Exclude);
            if (downloads > 0 && page != null && page.isActiveAndEnabled)
            {
                page.AskToMoveDownloads(input, target, old, downloads);
                return;
            }
            await Apply(input, old, move: false, keepOld: downloads > 0);
        }

        /// <summary>Sets the folder, then moves the downloads or remembers the old folder's.</summary>
        internal static async System.Threading.Tasks.Task Apply(string input, string old, bool move, bool keepOld)
        {
            if (_busy) return;
            _busy = true;
            try
            {
                var outcome = await DownloadFolder.Use(input);
                if (outcome.Error != null)
                {
                    Notify.Error(outcome.Error);
                    return;
                }
                Notify.Success($"Downloads go to {outcome.Path}." + (outcome.Note != null ? " " + outcome.Note : ""));
                DownloadLibrary.Choices.ForgetEarlierDownloadFolder(outcome.Path);
                if (move)
                {
                    await LibraryActions.MoveDownloads(old, outcome.Path);
                    return;
                }
                if (keepOld) DownloadLibrary.Choices.AddEarlierDownloadFolder(old);
                await BrowserServices.Instance.OpenFolderAsync(outcome.Path);
                _ = DownloadLibrary.RescanAsync(outcome.Path);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Changing the download folder failed: {e}");
                Notify.Error("Changing the download folder failed. Details are in the BepInEx log.");
            }
            finally
            {
                _busy = false;
            }
        }
    }
}
