// Adapted from YargNetplay (src/UI/OnlinePage.cs), https://github.com/Johnnycyan/YargNetplay, MIT License.
// Kept: cloning the Profiles page, stripping its logic, registering with MenuManager, list rows from the profile row
// prefab, the folder row and button row, AlignWithOptions, ColoredButtonRef. The page's content is new.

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
using YARG.Menu.Navigation;
using YargSongBrowser.Browse;
using YargSongBrowser.Downloads;
using YargSongBrowser.Game;
using YargSongBrowser.Sources;

namespace YargSongBrowser.UI
{
    /// <summary>
    /// The full-screen Song Browser page. Built at runtime by cloning YARG's Profiles page (header, list, sidebar,
    /// buttons) and re-purposing its parts, then registered with YARG's MenuManager so it opens, hides the main menu
    /// and goes Back like any other YARG page.
    ///
    /// Left: the results, one row per chart file, with a status button (Download, 45%, In Library...). Right: the
    /// selected song's actions, the search and its filters, and the download folder.
    ///
    /// Controller: Up/Down move, Green downloads the selected song, Yellow focuses the search box (the on-screen
    /// keyboard plugin opens on it), Blue switches the sort, Orange cycles the instrument, Red goes back. Reaching the
    /// end of the list loads the next page.
    /// </summary>
    internal sealed class SongBrowserPage : MonoBehaviour
    {
        /// <summary>Not a real YARG menu; YargNetplay uses 4242.</summary>
        public const MenuManager.Menu MenuId = (MenuManager.Menu) 4361;

        private const int PageSize = 25;
        private const float ButtonGap = 10;

        private static readonly AccessTools.FieldRef<MenuManager, Dictionary<MenuManager.Menu, MenuObject>> Menus =
            AccessTools.FieldRefAccess<MenuManager, Dictionary<MenuManager.Menu, MenuObject>>("_menus");
        private static readonly AccessTools.FieldRef<NavigatableButton, Button.ButtonClickedEvent> NavOnClick =
            AccessTools.FieldRefAccess<NavigatableButton, Button.ButtonClickedEvent>("_onClick");
        private static readonly AccessTools.FieldRef<NavigatableBehaviour, GameObject> SelectedVisual =
            AccessTools.FieldRefAccess<NavigatableBehaviour, GameObject>("_selectedVisual");
        private static readonly AccessTools.FieldRef<NavigatableBehaviour, bool> SelectOnClick =
            AccessTools.FieldRefAccess<NavigatableBehaviour, bool>("_selectOnClick");

        private static readonly (SongSort Sort, string Label)[] Sorts =
        {
            (SongSort.MostDownloaded, "Most Downloaded"),
            (SongSort.Newest, "Newest"),
        };

        private GameObject _rowPrefab, _headerPrefab;
        private Transform _list;
        private NavigationGroup _listGroup;
        private TMP_Text _sidebarTitle;
        private TMP_InputField _searchField;
        private TMP_Dropdown _instrumentDropdown, _sortDropdown;
        private Toggle _hideConsToggle;
        private TMP_Text _folderLabel;
        private TMP_InputField _folderField;
        private ColoredButtonRef _changeFolder, _openFolder, _big, _left, _right;

        private readonly List<Row> _rows = new List<Row>();
        private TMP_Text _summary;
        private Row _footer;
        private SongFile _selected;
        private int _drawnVersion = -1;
        private bool _restoringSelection;
        private string _lastSearchText = "";

        private bool _busy;
        private float _nextRefresh;

        private static BrowserServices Services => BrowserServices.Instance;
        private static BrowseResults Results => Services.Results;

        /// <summary>One song row (or the footer, with no song).</summary>
        private sealed class Row
        {
            public SongRowView View;
            public TMP_Text Text;
            public TMP_Text StatusText;
            public GameObject StatusButton;
            public SongFile Song;
            public string ShownLabel, ShownStatus;
        }

        // ------------------------------------------------------------ creation

        /// <summary>Called when the main menu starts (each time the menu scene loads). False if the page can't be built.</summary>
        public static bool Create(MenuManager manager)
        {
            var menus = Menus(manager);
            if (menus.ContainsKey(MenuId)) return true;
            if (!menus.TryGetValue(MenuManager.Menu.ProfileList, out var source))
            {
                Plugin.Log.LogWarning("YARG's Profiles page not found; the Song Browser page is off.");
                return false;
            }

            // The source page is inactive, so the clone's components don't wake up until we're done with them.
            var go = Instantiate(source.gameObject, source.transform.parent);
            go.SetActive(false);
            go.name = "SongBrowserMenu";
            try
            {
                var template = ProfilesTemplate.For(go);
                var (rowPrefab, headerPrefab) = template.Strip(go);
                StripBehaviour(go);

                AccessTools.Field(typeof(MenuObject), "<Menu>k__BackingField").SetValue(go.GetComponent<MenuObject>(), MenuId);
                go.AddComponent<SongBrowserPage>().Build(template, rowPrefab, headerPrefab);
                menus[MenuId] = go.GetComponent<MenuObject>();
                Plugin.Log.LogInfo($"Song Browser page built ({(template.Tabbed ? "nightly" : "v0.15")} Profiles layout).");
                return true;
            }
            catch
            {
                Destroy(go);
                throw;
            }
        }

        /// <summary>Removes serialized click handlers and localization so cloned YARG widgets only do what we wire up.</summary>
        private static void StripBehaviour(GameObject root)
        {
            foreach (var localize in root.GetComponentsInChildren<LocalizeText>(true)) DestroyImmediate(localize);
            foreach (var button in root.GetComponentsInChildren<Button>(true)) button.onClick = new Button.ButtonClickedEvent();
            foreach (var nav in root.GetComponentsInChildren<NavigatableButton>(true)) NavOnClick(nav) = new Button.ButtonClickedEvent();
            foreach (var toggle in root.GetComponentsInChildren<Toggle>(true)) toggle.onValueChanged = new Toggle.ToggleEvent();
            foreach (var field in root.GetComponentsInChildren<TMP_InputField>(true))
            {
                field.onValueChanged = new TMP_InputField.OnChangeEvent();
                field.onEndEdit = new TMP_InputField.SubmitEvent();
                field.onSubmit = new TMP_InputField.SubmitEvent();
                field.onSelect = new TMP_InputField.SelectionEvent();
                field.onDeselect = new TMP_InputField.SelectionEvent();
            }
            foreach (var dropdown in root.GetComponentsInChildren<TMP_Dropdown>(true))
                dropdown.onValueChanged = new TMP_Dropdown.DropdownEvent();
            ProfilesTemplate.StripTooltips(root);
        }

        private void Build(ProfilesTemplate template, GameObject rowPrefab, GameObject headerPrefab)
        {
            _rowPrefab = rowPrefab;
            _headerPrefab = headerPrefab;

            var header = Require(transform, template.Header);
            Require(header, "Single Header Text").GetComponent<TMP_Text>().text = "Song Browser";
            Require(header, "Button").GetComponent<Button>().onClick.AddListener(Back);

            _list = Require(transform, template.ListContent);
            _listGroup = Require(transform, template.List).GetComponent<NavigationGroup>()
                         ?? throw new InvalidOperationException("The list has no NavigationGroup");

            var sidebar = Require(transform, template.Sidebar);
            _sidebarTitle = Require(sidebar, "Header/Profile Name Container/Profile Name").GetComponent<TMP_Text>();
            _sidebarTitle.richText = true;
            var edit = sidebar.Find("Header/Profile Name Container/Edit");
            if (edit != null) edit.gameObject.SetActive(false);
            // "Profile Picture Container" in newer nightlies.
            var picture = sidebar.Find("Header/Profile Picture") ?? sidebar.Find("Header/Profile Picture Container");
            if (picture != null) picture.gameObject.SetActive(false);

            var options = Require(sidebar, "ScrollView/Viewport/Content");
            var textRow = Require(options, "Input Calibration");
            var instrumentRow = Require(options, "Instrument Select");
            var sortRow = Require(options, "Engine Preset");
            var toggleRow = Require(options, "Lefty Flip");
            var buttons = Require(sidebar, "Buttons");

            // Top to bottom: search, instrument, sort, hide CONs, then the download folder and its buttons.
            var searchRow = Instantiate(textRow.gameObject, options).transform;
            searchRow.name = "Browse Search";
            searchRow.SetSiblingIndex(0);
            SetOptionName(searchRow, "SEARCH");
            _searchField = Require(searchRow, "InputField/Field").GetComponent<TMP_InputField>();
            _searchField.contentType = TMP_InputField.ContentType.Standard;
            _searchField.lineType = TMP_InputField.LineType.SingleLine;
            _searchField.characterLimit = 100;
            if (_searchField.placeholder is TMP_Text searchHint) searchHint.text = "Artist, title, album...";
            _searchField.onEndEdit.AddListener(OnSearchEdited);

            instrumentRow.name = "Browse Instrument";
            instrumentRow.SetSiblingIndex(1);
            SetOptionName(instrumentRow, "INSTRUMENT");
            _instrumentDropdown = instrumentRow.GetComponentInChildren<TMP_Dropdown>(true);
            _instrumentDropdown.ClearOptions();
            _instrumentDropdown.AddOptions(SongRow.Instruments.Select(i => i.Label).ToList());
            _instrumentDropdown.onValueChanged.AddListener(OnInstrumentChosen);

            sortRow.name = "Browse Sort";
            sortRow.SetSiblingIndex(2);
            SetOptionName(sortRow, "SORT BY");
            _sortDropdown = sortRow.GetComponentInChildren<TMP_Dropdown>(true);
            _sortDropdown.ClearOptions();
            _sortDropdown.AddOptions(Sorts.Select(s => s.Label).ToList());
            _sortDropdown.onValueChanged.AddListener(OnSortChosen);

            toggleRow.name = "Browse Hide Cons";
            toggleRow.SetSiblingIndex(3);
            SetOptionName(toggleRow, "HIDE ROCK BAND CONS");
            _hideConsToggle = Require(toggleRow, "Toggle/Toggle").GetComponent<Toggle>();
            _hideConsToggle.onValueChanged.AddListener(OnHideConsChanged);

            BuildFolderRows(options, textRow, buttons, 4);

            var keep = new HashSet<Transform> { searchRow, instrumentRow, sortRow, toggleRow };
            foreach (Transform option in options)
                option.gameObject.SetActive(keep.Contains(option) || option.name.StartsWith("Download Folder"));

            _big = new ColoredButtonRef(Require(buttons, "Edit Profile"));
            _left = new ColoredButtonRef(Require(buttons, "Add New Device"));
            _right = new ColoredButtonRef(Require(buttons, "Remove Device"));
            AlignWithOptions(buttons, (RectTransform) options);
        }

        private static Transform Require(Transform root, string path) =>
            root.Find(path) ?? throw new InvalidOperationException($"'{path}' not found under {root.name}");

        private static void SetOptionName(Transform row, string text)
        {
            var label = row.Find("Option Name")?.GetComponent<TMP_Text>();
            if (label != null) label.text = text;
        }

        /// <summary>
        /// The download folder: a copy of a text row showing the path (editable), and a row of two of the sidebar's
        /// half-width buttons (Change Folder opens YARG's own folder picker, Open Folder the file manager).
        /// </summary>
        private void BuildFolderRows(Transform options, Transform template, Transform buttons, int siblingIndex)
        {
            var folderRow = Instantiate(template.gameObject, options).transform;
            folderRow.name = "Download Folder";
            folderRow.SetSiblingIndex(siblingIndex);
            _folderLabel = Require(folderRow, "Option Name").GetComponent<TMP_Text>();
            _folderLabel.richText = true;
            _folderField = Require(folderRow, "InputField/Field").GetComponent<TMP_InputField>();
            _folderField.contentType = TMP_InputField.ContentType.Standard;
            _folderField.lineType = TMP_InputField.LineType.SingleLine;
            _folderField.characterLimit = 0;
            if (_folderField.placeholder is TMP_Text placeholder) placeholder.text = "Download folder";
            _folderField.onEndEdit.AddListener(text =>
            {
                if (text != DownloadFolder.Current) ChangeFolder(text);
            });

            (_changeFolder, _openFolder) = AddButtonRow(options, template, buttons, "Download Folder Buttons", folderRow.GetSiblingIndex() + 1);
        }

        /// <summary>A row of two of the sidebar's half-width buttons among the options, as tall as <paramref name="template"/>.</summary>
        private static (ColoredButtonRef Left, ColoredButtonRef Right) AddButtonRow(
            Transform options, Transform template, Transform buttons, string name, int siblingIndex)
        {
            var row = new GameObject(name, typeof(RectTransform));
            row.transform.SetParent(options, false);
            row.transform.SetSiblingIndex(siblingIndex);
            // Newer nightlies size option rows by their LayoutElement and leave the rect's own height at 0.
            var element = template.GetComponent<LayoutElement>();
            float height = element != null && element.preferredHeight > 0
                ? element.preferredHeight
                : ((RectTransform) template).sizeDelta.y;
            ((RectTransform) row.transform).sizeDelta = new Vector2(((RectTransform) template).sizeDelta.x, height);
            var layout = row.AddComponent<LayoutElement>();
            layout.minHeight = layout.preferredHeight = height;
            var group = row.AddComponent<HorizontalLayoutGroup>();
            group.spacing = ButtonGap;
            group.childControlWidth = group.childControlHeight = true;
            group.childForceExpandWidth = group.childForceExpandHeight = true;

            return (new ColoredButtonRef(Instantiate(Require(buttons, "Add New Device"), row.transform)),
                    new ColoredButtonRef(Instantiate(Require(buttons, "Remove Device"), row.transform)));
        }

        /// <summary>
        /// Lines the sidebar's own buttons up with the option rows. Their anchors are offsets made for the older,
        /// narrower sidebar: in newer nightlies the half buttons overlap and reach past the option rows.
        /// </summary>
        private static void AlignWithOptions(Transform buttons, RectTransform options)
        {
            var padding = options.GetComponent<LayoutGroup>()?.padding;
            if (padding == null) return;
            float left = padding.left, right = padding.right;
            for (var t = options; t != buttons.parent; t = (RectTransform) t.parent)
            {
                left += t.offsetMin.x;
                right -= t.offsetMax.x;
            }
            var own = (RectTransform) buttons;
            left -= own.offsetMin.x;
            right += own.offsetMax.x;

            float middle = (left - right) / 2;
            Place(buttons.Find("Edit Profile"), 0, 1, left, -right);
            Place(buttons.Find("Add New Device"), 0, 0.5f, left, middle - ButtonGap / 2);
            Place(buttons.Find("Remove Device"), 0.5f, 1, middle + ButtonGap / 2, -right);

            static void Place(Transform button, float anchorMin, float anchorMax, float offsetMin, float offsetMax)
            {
                if (button == null) return;
                var rect = (RectTransform) button;
                rect.anchorMin = new Vector2(anchorMin, rect.anchorMin.y);
                rect.anchorMax = new Vector2(anchorMax, rect.anchorMax.y);
                rect.offsetMin = new Vector2(offsetMin, rect.offsetMin.y);
                rect.offsetMax = new Vector2(offsetMax, rect.offsetMax.y);
            }
        }

        // ------------------------------------------------------------ lifecycle

        private void OnEnable()
        {
            try
            {
                NavSchemes.Push(new List<NavigationScheme.Entry>
                {
                    NavigationScheme.Entry.NavigateUp,
                    NavigationScheme.Entry.NavigateDown,
                    NavSchemes.Entry(MenuAction.Green, "Menu.Common.Confirm", ConfirmSelected),
                    NavSchemes.Entry(MenuAction.Red, "Menu.Common.Back", Back),
                    NavSchemes.Entry(MenuAction.Yellow, "Menu.MusicLibrary.Search", FocusSearch),
                    NavSchemes.Entry(MenuAction.Blue, "Menu.Filters.SortedBy", NextSort),
                    NavSchemes.Entry(MenuAction.Orange, "Menu.DifficultySelect.Instrument", NextInstrument),
                });
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not set the page's controller actions: {e.Message}");
            }

            _instrumentDropdown.SetValueWithoutNotify(InstrumentIndex(Plugin.BrowseInstrument.Value));
            _sortDropdown.SetValueWithoutNotify(Math.Max(0, Array.FindIndex(Sorts, s => s.Sort == Plugin.BrowseSort.Value)));
            _hideConsToggle.SetIsOnWithoutNotify(Plugin.HideCons.Value);
            Results.HideCons = Plugin.HideCons.Value;

            _ = Services.OpenFolderAsync(DownloadFolder.Current);
            if (!Results.Started) Search();
            _drawnVersion = -1;
            Refresh();
        }

        private void OnDisable()
        {
            try { NavSchemes.Pop(); }
            catch (Exception e) { Plugin.Log.LogWarning($"Could not restore controller actions: {e.Message}"); }
        }

        private void Update()
        {
            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.2f;
            try
            {
                Refresh();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Song Browser page update failed: {e}");
                _nextRefresh = Time.unscaledTime + 5f; // don't flood the log
            }
        }

        private static void Back() => MenuManager.Instance.PopMenu();

        // ------------------------------------------------------------ searching

        private void Search()
        {
            string text = _searchField.text.Trim();
            if (text.Length > 0 && text.Length < 3)
            {
                Notify.Info("Type at least 3 letters to search, or clear the search to browse.");
                return;
            }
            _lastSearchText = text;
            var query = new SearchQuery { Text = text, Records = PageSize, Sort = Plugin.BrowseSort.Value };
            string instrument = Plugin.BrowseInstrument.Value;
            if (!string.IsNullOrEmpty(instrument)) query.Filter("instrument", instrument);
            _ = Results.SearchAsync(Services.Source, query);
        }

        private void OnSearchEdited(string text)
        {
            if (text.Trim() != _lastSearchText) Search();
        }

        private void FocusSearch()
        {
            _searchField.Select();
            _searchField.ActivateInputField();
        }

        private static int InstrumentIndex(string code)
        {
            for (int i = 0; i < SongRow.Instruments.Count; i++)
                if ((SongRow.Instruments[i].Code ?? "") == (code ?? "")) return i;
            return 0;
        }

        private void OnInstrumentChosen(int index)
        {
            index = Mathf.Clamp(index, 0, SongRow.Instruments.Count - 1);
            Plugin.BrowseInstrument.Value = SongRow.Instruments[index].Code ?? "";
            Search();
        }

        private void NextInstrument()
        {
            int next = (InstrumentIndex(Plugin.BrowseInstrument.Value) + 1) % SongRow.Instruments.Count;
            _instrumentDropdown.SetValueWithoutNotify(next);
            OnInstrumentChosen(next);
        }

        private void OnSortChosen(int index)
        {
            Plugin.BrowseSort.Value = Sorts[Mathf.Clamp(index, 0, Sorts.Length - 1)].Sort;
            Search();
        }

        private void NextSort()
        {
            int next = (Math.Max(0, Array.FindIndex(Sorts, s => s.Sort == Plugin.BrowseSort.Value)) + 1) % Sorts.Length;
            _sortDropdown.SetValueWithoutNotify(next);
            OnSortChosen(next);
        }

        private void OnHideConsChanged(bool on)
        {
            Plugin.HideCons.Value = on;
            Results.HideCons = on;
        }

        // ------------------------------------------------------------ the list

        private void Refresh()
        {
            if (Results.Version != _drawnVersion)
            {
                DrawList();
                _drawnVersion = Results.Version;
            }
            foreach (var row in _rows) UpdateRow(row);
            UpdateFooter();
            UpdateSidebar();
        }

        /// <summary>Appends rows when the results only grew (the next page); otherwise rebuilds the list.</summary>
        private void DrawList()
        {
            var visible = Results.Visible;
            bool grewOnly = _summary != null && _rows.Count <= visible.Count &&
                            _rows.Select((r, i) => r.Song.Key == visible[i].Key).All(same => same);
            int? selectedIndex = _listGroup.SelectedIndex;
            int oldCount = _rows.Count;
            if (!grewOnly) Clear();

            if (_summary == null) _summary = AddHeader("");
            _summary.text = SummaryText();

            // The footer stays last: take it out while appending.
            if (_footer != null)
            {
                _listGroup.ClearNavigatables();
                Destroy(_footer.View.gameObject);
                _footer = null;
                foreach (var row in _rows) _listGroup.AddNavigatable(row.View);
            }

            string instrument = NullIfEmpty(Plugin.BrowseInstrument.Value);
            for (int i = _rows.Count; i < visible.Count; i++)
                _rows.Add(AddSongRow(visible[i], instrument));
            _footer = AddRow(null, OnFooterSelected, FooterConfirmed);

            // A new list starts at its first row. After a page is appended, the selection stays put; if it was on the
            // footer, it moves to the first new row (or back onto the footer, when the page added nothing visible).
            int select = !grewOnly || selectedIndex == null ? 0
                : selectedIndex.Value >= oldCount ? Math.Min(oldCount, _rows.Count) : selectedIndex.Value;
            _restoringSelection = true;
            try { _listGroup.SelectAt(select, SelectionOrigin.Programmatically); }
            finally { _restoringSelection = false; }
        }

        /// <summary>Reaching the end of the list loads the next page; a selection the page itself moves there doesn't.</summary>
        private void OnFooterSelected()
        {
            _selected = null;
            if (!_restoringSelection && Results.HasMore) _ = Results.LoadMoreAsync();
        }

        private void Clear()
        {
            _listGroup.ClearNavigatables();
            foreach (Transform child in _list) Destroy(child.gameObject);
            _rows.Clear();
            _summary = null;
            _footer = null;
            _selected = null;
        }

        private string SummaryText()
        {
            var parts = new List<string>();
            parts.Add(Results.Query != null && Results.Query.Text.Length > 0
                ? $"Search \"{SongRow.Escape(Results.Query.Text)}\""
                : Sorts.FirstOrDefault(s => s.Sort == Plugin.BrowseSort.Value).Label);
            string instrument = SongRow.Instruments[InstrumentIndex(Plugin.BrowseInstrument.Value)].Label;
            if (instrument != "Any") parts.Add(instrument);
            if (Results.TotalFiltered > 0) parts.Add($"{Results.TotalFiltered:N0} songs on {Services.Source.Name}");
            if (Results.HiddenCount > 0) parts.Add($"{Results.HiddenCount} CONs hidden");
            return $"<size=70%>{string.Join("  ·  ", parts)}</size>";
        }

        private Row AddSongRow(SongFile song, string instrument)
        {
            var row = AddRow(song, () => _selected = song, () => Act(song));
            row.ShownLabel = SongRow.Label(song, instrument);
            row.Text.text = row.ShownLabel;
            return row;
        }

        private Row AddRow(SongFile song, Action onSelected, Action onConfirm)
        {
            var go = Instantiate(_rowPrefab, _list);

            // Swap the profile row's logic for ours, keeping its selection visual.
            var profileView = go.GetComponents<NavigatableBehaviour>().FirstOrDefault();
            var visual = profileView != null ? SelectedVisual(profileView) : null;
            if (profileView != null) DestroyImmediate(profileView);
            go.SetActive(false);
            var view = go.AddComponent<SongRowView>();
            SelectedVisual(view) = visual;
            SelectOnClick(view) = true;
            view.WhenSelected = onSelected;
            view.WhenConfirmed = onConfirm;
            StripBehaviour(go);

            var text = Require(go.transform, "Profile Name").GetComponent<TMP_Text>();
            text.richText = true;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Ellipsis;

            var row = new Row { View = view, Text = text, Song = song };
            var group = go.transform.Find("Connect Group");
            var connect = group != null ? group.Find("Connect") : null;
            if (song != null && connect != null)
            {
                group.gameObject.SetActive(true);
                connect.gameObject.SetActive(true);
                row.StatusButton = connect.gameObject;
                row.StatusText = connect.GetComponentInChildren<TMP_Text>(true);
                var button = connect.GetComponentInChildren<Button>(true);
                if (button != null) button.onClick.AddListener(() => Act(song));
                var delete = group.Find("Delete");
                if (delete != null) delete.gameObject.SetActive(false);
            }
            else if (group != null)
            {
                group.gameObject.SetActive(false);
            }
            var disconnect = go.transform.Find("Disconnect Group");
            if (disconnect != null) disconnect.gameObject.SetActive(false);

            go.SetActive(true);
            _listGroup.AddNavigatable(view);
            return row;
        }

        private TMP_Text AddHeader(string text)
        {
            var go = Instantiate(_headerPrefab, _list);
            foreach (var localize in go.GetComponentsInChildren<LocalizeText>(true)) DestroyImmediate(localize);
            ProfilesTemplate.StripTooltips(go);
            var label = go.GetComponentInChildren<TMP_Text>();
            label.richText = true;
            label.text = text;
            return label;
        }

        private void UpdateRow(Row row)
        {
            if (row.StatusText == null) return;
            var action = ActionFor(row.Song, out var item);
            string status = SongRow.Status(action, item);
            if (status == row.ShownStatus) return;
            row.ShownStatus = status;
            string color = action switch
            {
                RowAction.Installed => SongRow.Good,
                RowAction.Retry => SongRow.Bad,
                RowAction.Busy => SongRow.Muted,
                _ => null,
            };
            row.StatusText.richText = true;
            row.StatusText.text = color != null ? $"<color={color}>{status}</color>" : status;
        }

        private void UpdateFooter()
        {
            if (_footer == null) return;
            string text;
            if (Results.Loading) text = "Loading...";
            else if (Results.Error != null) text = $"<color={SongRow.Bad}>{SongRow.Escape(Results.Error)}</color>  <size=70%>Confirm to try again</size>";
            else if (Results.HasMore) text = "More songs...";
            else if (Results.Visible.Count == 0)
                text = Results.HiddenCount > 0 ? "Only Rock Band CONs found. Turn off Hide Rock Band CONs to see them." : "No songs found.";
            else text = "<size=70%>End of results</size>";
            if (text != _footer.ShownLabel)
            {
                _footer.ShownLabel = text;
                _footer.Text.text = text;
            }
        }

        private void FooterConfirmed()
        {
            if (Results.Error != null) _ = Results.RetryAsync();
            else if (Results.HasMore) _ = Results.LoadMoreAsync();
        }

        private void ConfirmSelected()
        {
            var selected = _listGroup.SelectedBehaviour as SongRowView;
            if (selected != null) selected.Confirm();
        }

        // ------------------------------------------------------------ downloads

        private static RowAction ActionFor(SongFile song, out DownloadItem item)
        {
            item = Services.Queue?.Find(song);
            return SongRow.Action(song, item, Services.Index?.Find(song));
        }

        private void Act(SongFile song)
        {
            if (song == null) return;
            var action = ActionFor(song, out var item);
            switch (action)
            {
                case RowAction.Download:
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
                    Notify.Info($"{song.Title} is already downloaded.");
                    break;
            }
        }

        private void CancelSelected()
        {
            var item = _selected != null ? Services.Queue?.Find(_selected) : null;
            if (item != null) Services.Queue.Cancel(item);
        }

        private void OpenSongPage()
        {
            if (_selected != null && _selected.DetailUrl.Length > 0) Application.OpenURL(_selected.DetailUrl);
        }

        // ------------------------------------------------------------ sidebar

        private void UpdateSidebar()
        {
            var colors = MenuData.Colors;
            var song = _selected;
            string title = song == null ? "Song Browser"
                : $"{SongRow.Escape(song.Title)}<size=60%>\n<color={SongRow.Muted}>{SongRow.Escape(song.Artist)}</color></size>";
            if (_sidebarTitle.text != title) _sidebarTitle.text = title;

            if (song == null)
            {
                _big.Hide();
                _left.Hide();
                _right.Hide();
            }
            else
            {
                var action = ActionFor(song, out var item);
                switch (action)
                {
                    case RowAction.Busy:
                        _big.Set(item?.State == DownloadState.Downloading ? "Downloading " + SongRow.Status(action, item) : SongRow.Status(action, item),
                            null, enabled: false);
                        _right.Set("Cancel", CancelSelected, color: colors.CancelButton);
                        break;
                    case RowAction.Installed:
                        _big.Set("In Library", null, enabled: false);
                        _right.Hide();
                        break;
                    default:
                        _big.Set(SongRow.Status(action, item), () => Act(song), color: colors.ConfirmButton);
                        _right.Hide();
                        break;
                }
                _left.Set("Song Page", OpenSongPage, enabled: song.DetailUrl.Length > 0, color: colors.DarkButton);
            }

            UpdateFolderRows(colors);
        }

        private void UpdateFolderRows(MenuColors colors)
        {
            string folder = DownloadFolder.Current;
            bool scanned = DownloadFolder.InYargSongFolders(folder);
            string status = _busy ? $"<color={SongRow.Muted}>Checking...</color>"
                : scanned ? $"<color={SongRow.Good}>In YARG's song folders</color>"
                : $"<color={SongRow.Warn}>Not in YARG's song folders yet</color>";
            string label = $"DOWNLOAD FOLDER  <size=70%>{status}</size>";
            if (_folderLabel.text != label) _folderLabel.text = label;
            if (!_folderField.isFocused && _folderField.text != folder) _folderField.text = folder;
            _folderField.interactable = !_busy;

            _changeFolder.Set(scanned ? "Change Folder" : "Add to Song Folders", scanned ? BrowseFolder : (Action) (() => ChangeFolder(folder)),
                enabled: !_busy, color: scanned ? colors.DarkButton : colors.ConfirmButton);
            _openFolder.Set("Open Folder", OpenFolder, enabled: !_busy, color: colors.DarkButton);
        }

        private void BrowseFolder()
        {
            if (_busy) return;
            FileExplorerHelper.OpenChooseFolder(DownloadFolder.Current, ChangeFolder);
        }

        private static void OpenFolder()
        {
            string folder = DownloadFolder.Current;
            if (!System.IO.Directory.Exists(folder))
            {
                Notify.Info("The download folder doesn't exist yet. It's created with the first download.");
                return;
            }
            FileExplorerHelper.OpenFolder(folder);
        }

        private async void ChangeFolder(string input)
        {
            if (_busy || string.IsNullOrWhiteSpace(input)) return;
            if (Services.DownloadsRunning)
            {
                Notify.Warning("Wait for the downloads to finish before changing the download folder.");
                _folderField.text = DownloadFolder.Current;
                return;
            }
            _busy = true;
            try
            {
                var outcome = await DownloadFolder.Use(input);
                if (outcome.Error != null) Notify.Error(outcome.Error);
                else
                {
                    Notify.Success($"Downloads go to {outcome.Path}." + (outcome.Note != null ? " " + outcome.Note : ""));
                    await Services.OpenFolderAsync(outcome.Path);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Changing the download folder failed: {e}");
                Notify.Error("Changing the download folder failed. Details are in the BepInEx log.");
            }
            finally
            {
                _busy = false;
                if (this != null) _folderField.text = DownloadFolder.Current;
            }
        }

        private static string NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;

        // ------------------------------------------------------------ helpers

        /// <summary>One of YARG's colored buttons, relabelled and rewired.</summary>
        private sealed class ColoredButtonRef
        {
            private readonly GameObject _root;
            private readonly ColoredButton _button;
            private Action _action;
            private string _shown;

            public ColoredButtonRef(Transform root)
            {
                _root = root.gameObject;
                _button = root.GetComponent<ColoredButton>();
                _button.OnClick.AddListener(() => _action?.Invoke());
            }

            public void Set(string label, Action action, bool enabled = true, Color? color = null)
            {
                _action = enabled ? action : null;
                // Only touch the visuals when something changed: this runs five times a second.
                string shown = $"{label}|{enabled}|{color}";
                if (shown == _shown && _root.activeSelf) return;
                _shown = shown;
                _root.SetActive(true);
                _button.Text.text = label;
                if (!enabled)
                {
                    _button.DisableButton();
                    return;
                }
                _button.EnableButton();
                if (color is Color c) _button.SetBackgroundAndTextColor(c);
            }

            public void Hide()
            {
                _shown = null;
                if (_root.activeSelf) _root.SetActive(false);
            }
        }
    }
}
