// Adapted from YargNetplay (src/UI/OnlinePage.cs), https://github.com/Johnnycyan/YargNetplay, MIT License.
// Kept: cloning the Profiles page, stripping its logic, registering with MenuManager, the folder row and button row,
// AlignWithOptions, ColoredButtonRef. The page's content is new.

using System;
using System.Collections.Generic;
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
using YargSongBrowser.Game;

namespace YargSongBrowser.UI
{
    /// <summary>
    /// The full-screen Song Browser page. Built at runtime by cloning YARG's Profiles page (header, list, sidebar,
    /// buttons) and re-purposing its parts, then registered with YARG's MenuManager so it opens, hides the main menu
    /// and goes Back like any other YARG page.
    ///
    /// For now the sidebar holds the download folder setting and the list explains what's coming; the list becomes
    /// the search results in Phase 4.
    /// </summary>
    internal sealed class SongBrowserPage : MonoBehaviour
    {
        /// <summary>Not a real YARG menu; YargNetplay uses 4242.</summary>
        public const MenuManager.Menu MenuId = (MenuManager.Menu) 4361;

        private static readonly AccessTools.FieldRef<MenuManager, Dictionary<MenuManager.Menu, MenuObject>> Menus =
            AccessTools.FieldRefAccess<MenuManager, Dictionary<MenuManager.Menu, MenuObject>>("_menus");
        private static readonly AccessTools.FieldRef<NavigatableButton, Button.ButtonClickedEvent> NavOnClick =
            AccessTools.FieldRefAccess<NavigatableButton, Button.ButtonClickedEvent>("_onClick");

        private const float ButtonGap = 10;

        private ProfilesTemplate _template;
        private GameObject _headerPrefab;
        private Transform _list;
        private TMP_Text _sidebarTitle;
        private TMP_Text _folderLabel;
        private TMP_InputField _folderField;
        private ColoredButtonRef _changeFolder, _openFolder, _big, _left, _right;

        private bool _busy;
        private float _nextRefresh;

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
                var (_, headerPrefab) = template.Strip(go);
                StripBehaviour(go);

                AccessTools.Field(typeof(MenuObject), "<Menu>k__BackingField").SetValue(go.GetComponent<MenuObject>(), MenuId);
                go.AddComponent<SongBrowserPage>().Build(template, headerPrefab);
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

        private void Build(ProfilesTemplate template, GameObject headerPrefab)
        {
            _template = template;
            _headerPrefab = headerPrefab;

            var header = Require(transform, template.Header);
            Require(header, "Single Header Text").GetComponent<TMP_Text>().text = "Song Browser";
            Require(header, "Button").GetComponent<Button>().onClick.AddListener(Back);

            _list = Require(transform, template.ListContent);

            var sidebar = Require(transform, template.Sidebar);
            _sidebarTitle = Require(sidebar, "Header/Profile Name Container/Profile Name").GetComponent<TMP_Text>();
            _sidebarTitle.text = "Downloads";
            var edit = sidebar.Find("Header/Profile Name Container/Edit");
            if (edit != null) edit.gameObject.SetActive(false);
            // "Profile Picture Container" in newer nightlies.
            var picture = sidebar.Find("Header/Profile Picture") ?? sidebar.Find("Header/Profile Picture Container");
            if (picture != null) picture.gameObject.SetActive(false);

            var options = Require(sidebar, "ScrollView/Viewport/Content");
            var textRow = Require(options, "Input Calibration");
            var buttons = Require(sidebar, "Buttons");
            BuildFolderRows(options, textRow, buttons);
            foreach (Transform option in options)
                option.gameObject.SetActive(option.name.StartsWith("Download Folder"));

            _big = new ColoredButtonRef(Require(buttons, "Edit Profile"));
            _left = new ColoredButtonRef(Require(buttons, "Add New Device"));
            _right = new ColoredButtonRef(Require(buttons, "Remove Device"));
            _left.Hide();
            _right.Hide();
            AlignWithOptions(buttons, (RectTransform) options);

            FillList();
        }

        private static Transform Require(Transform root, string path) =>
            root.Find(path) ?? throw new InvalidOperationException($"'{path}' not found under {root.name}");

        /// <summary>
        /// The download folder: a copy of a text row showing the path (editable), and a row of two of the sidebar's
        /// half-width buttons (Change Folder opens YARG's own folder picker, Open Folder the file manager).
        /// </summary>
        private void BuildFolderRows(Transform options, Transform template, Transform buttons)
        {
            var folderRow = Instantiate(template.gameObject, options).transform;
            folderRow.name = "Download Folder";
            folderRow.SetAsFirstSibling();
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

        private void FillList()
        {
            foreach (Transform child in _list) Destroy(child.gameObject);
            AddHeader("Song Browser");
            AddHeader("<size=70%>Searching and downloading songs comes in the next update.</size>");
            AddHeader("<size=70%>For now, choose where downloaded songs go, on the right.</size>");
            AddHeader("<size=70%>That folder is added to YARG's song folders, so downloads stay in your library.</size>");
        }

        private void AddHeader(string text)
        {
            var go = Instantiate(_headerPrefab, _list);
            foreach (var localize in go.GetComponentsInChildren<LocalizeText>(true)) DestroyImmediate(localize);
            ProfilesTemplate.StripTooltips(go);
            var label = go.GetComponentInChildren<TMP_Text>();
            if (label == null) return;
            label.richText = true;
            label.text = text;
        }

        // ------------------------------------------------------------ lifecycle

        private void OnEnable()
        {
            try
            {
                NavSchemes.Push(new List<NavigationScheme.Entry>
                {
                    NavSchemes.Entry(MenuAction.Green, "Menu.Common.Confirm", BrowseFolder),
                    NavSchemes.Entry(MenuAction.Red, "Menu.Common.Back", Back),
                });
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not set the page's controller actions: {e.Message}");
            }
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
            _nextRefresh = Time.unscaledTime + 0.5f;
            Refresh();
        }

        private static void Back() => MenuManager.Instance.PopMenu();

        // ------------------------------------------------------------ state -> UI

        private void Refresh()
        {
            string folder = DownloadFolder.Current;
            bool scanned = DownloadFolder.InYargSongFolders(folder);
            var colors = MenuData.Colors;

            string status = _busy ? "<color=#9fb3c8>Checking...</color>"
                : scanned ? "<color=#80e080>In YARG's song folders</color>"
                : "<color=#ffc060>Not in YARG's song folders yet</color>";
            string label = $"DOWNLOAD FOLDER  <size=70%>{status}</size>";
            if (_folderLabel.text != label) _folderLabel.text = label;
            if (!_folderField.isFocused && _folderField.text != folder) _folderField.text = folder;
            _folderField.interactable = !_busy;

            _changeFolder.Set("Change Folder", BrowseFolder, enabled: !_busy, color: colors.DarkButton);
            _openFolder.Set("Open Folder", OpenFolder, enabled: !_busy, color: colors.DarkButton);
            if (scanned) _big.Hide();
            else _big.Set("Add to Song Folders", () => ChangeFolder(folder), enabled: !_busy, color: colors.ConfirmButton);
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
                Notify.Info("The download folder doesn't exist yet. It's created with the first download, or press Add to Song Folders.");
                return;
            }
            FileExplorerHelper.OpenFolder(folder);
        }

        private async void ChangeFolder(string input)
        {
            if (_busy || string.IsNullOrWhiteSpace(input)) return;
            _busy = true;
            Refresh();
            try
            {
                var outcome = await DownloadFolder.Use(input);
                if (outcome.Error != null) Notify.Error(outcome.Error);
                else Notify.Success($"Downloads go to {outcome.Path}." + (outcome.Note != null ? " " + outcome.Note : ""));
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Changing the download folder failed: {e}");
                Notify.Error("Changing the download folder failed. Details are in the BepInEx log.");
            }
            finally
            {
                _busy = false;
                if (this != null)
                {
                    _folderField.text = DownloadFolder.Current;
                    Refresh();
                }
            }
        }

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
                // Only touch the visuals when something changed: this runs twice a second.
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
                _root.SetActive(false);
            }
        }
    }
}
