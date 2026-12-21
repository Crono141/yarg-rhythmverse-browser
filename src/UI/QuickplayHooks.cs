using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;
using YARG.Menu.ListMenu;
using YARG.Menu.MusicLibrary;
using YargSongBrowser.Browse;
using YargSongBrowser.UI.Library;

namespace YargSongBrowser.UI
{
    /// <summary>
    /// The Song Browser's ways in from Quickplay's music library (1.7.0, Crono141, 2026-12-21), in place of its own
    /// main-menu entry (which made the main menu too tall with YargNetplay's Online entry):
    ///
    /// <list type="bullet">
    /// <item>More Options gets <b>Download Songs</b> and <b>Manage Library</b> at the bottom: a postfix on
    /// <c>MusicLibraryPopupMenu.CreateMainMenu</c>, which has already sorted and laid out YARG's own entries by then, so
    /// ours are simply added after them.</item>
    /// <item>A search gets a <b>Search Stores for "..."</b> row at the top of its results: a postfix on
    /// <c>MusicLibraryMenu.CreateViewList</c>. YARG notes where its section headers are while building the list
    /// (<c>CalculateCategoryHeaderIndices</c>), so that's run again after the row is put in.</item>
    /// </list>
    ///
    /// Both pages open on top of Quickplay, so Back returns there, and so does YARG after a song (it reopens the music
    /// library, the topmost menu on its list of ones to go back to). Each hook checks its targets first and fails soft.
    /// </summary>
    internal static class QuickplayHooks
    {
        /// <summary>The More Options entries are in; otherwise the main menu gets a (small) entry instead.</summary>
        public static bool MoreOptionsActive { get; private set; }

        public static bool SearchRowActive { get; private set; }

        private static FieldInfo _popupLibrary;
        private static MethodInfo _createItem, _closePopup;
        private static FieldInfo _searchField;
        private static MethodInfo _headerIndices;

        public static void Install(Harmony harmony)
        {
            try
            {
                InstallMoreOptions(harmony);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Quickplay's More Options couldn't get the Song Browser's entries: {e.Message}");
            }
            try
            {
                InstallSearchRow(harmony);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Quickplay's search couldn't get the Search Stores row: {e.Message}");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void InstallMoreOptions(Harmony harmony)
        {
            var create = AccessTools.Method("YARG.Menu.MusicLibrary.MusicLibraryPopupMenu:CreateMainMenu");
            var popupType = AccessTools.TypeByName("YARG.Menu.MusicLibrary.MusicLibraryPopupMenu");
            _popupLibrary = popupType != null ? AccessTools.Field(popupType, "_musicLibrary") : null;
            _createItem = AccessTools.Method("YARG.Menu.Common.PopupMenu:CreateItemUnlocalized");
            _closePopup = AccessTools.Method("YARG.Menu.Common.PopupMenu:Close");
            if (create == null || _popupLibrary == null || _createItem == null || _closePopup == null)
            {
                Plugin.Log.LogWarning("Quickplay's More Options wasn't found as expected; the Song Browser gets a main-menu entry instead.");
                return;
            }
            harmony.Patch(create, postfix: new HarmonyMethod(typeof(QuickplayHooks), nameof(MoreOptionsPostfix)));
            MoreOptionsActive = true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void InstallSearchRow(Harmony harmony)
        {
            var list = AccessTools.Method(typeof(MusicLibraryMenu), "CreateViewList");
            _headerIndices = AccessTools.Method(typeof(MusicLibraryMenu), "CalculateCategoryHeaderIndices");
            _searchField = AccessTools.Field(typeof(MusicLibraryMenu), "_searchField");
            // The header recount must take the finished list, or the row would shift YARG's section jumps: no row then.
            var parameters = _headerIndices?.GetParameters();
            bool recountFits = parameters != null && parameters.Length == 1 && parameters[0].ParameterType == typeof(List<ViewType>);
            if (list == null || !recountFits || _searchField == null)
            {
                Plugin.Log.LogWarning("Quickplay's song list wasn't found as expected; searches don't get a Search Stores row.");
                return;
            }
            harmony.Patch(list, postfix: new HarmonyMethod(typeof(QuickplayHooks), nameof(ViewListPostfix)));
            SearchRowActive = true;
        }

        // ------------------------------------------------------------ More Options

        private static void MoreOptionsPostfix(object __instance)
        {
            try
            {
                AddEntries(__instance);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Adding the Song Browser to More Options failed: {e.Message}");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AddEntries(object popup)
        {
            // Only in the library itself: not while picking a playlist, in a playlist or in Play a Show.
            if (!(_popupLibrary.GetValue(popup) is MusicLibraryMenu library) || library.MenuState != MenuState.Library) return;
            Add(popup, "Download Songs", () => SongBrowserMenu.OpenBrowser(null));
            Add(popup, "Manage Library", () => SongBrowserMenu.OpenLibraryFromQuickplay());
        }

        private static void Add(object popup, string text, Action action)
        {
            UnityAction run = () =>
            {
                _closePopup.Invoke(popup, null);
                action();
            };
            _createItem.Invoke(popup, new object[] { text, run, false });
        }

        // ------------------------------------------------------------ the search row

        private static void ViewListPostfix(MusicLibraryMenu __instance, List<ViewType> __result)
        {
            try
            {
                AddSearchRow(__instance, __result);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Adding the Search Stores row failed: {e.Message}");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AddSearchRow(MusicLibraryMenu library, List<ViewType> list)
        {
            if (list == null || library.MenuState != MenuState.Library) return;
            if (!(_searchField.GetValue(library) is SongSearchingField search) || !search.IsSearching) return;
            string text = StoreSearch.FromLibraryQuery(search.FullSearchQuery);
            if (text.Length == 0) return;
            list.Insert(0, new StoreSearchRowType(text));
            // YARG noted its section headers' places before the row went in: note them again, or Left/Right jump one off.
            _headerIndices.Invoke(library, new object[] { list });
        }
    }

    /// <summary>The "Search Stores for ..." row at the top of a Quickplay search, in the style of YARG's own button rows.</summary>
    internal sealed class StoreSearchRowType : ViewType
    {
        private readonly string _text;

        public StoreSearchRowType(string text) { _text = text; }

        public override BackgroundType Background => BackgroundType.Button;
        public override string StableId => "SongBrowser:StoreSearch";

        public override string GetPrimaryText(bool selected) =>
            FormatAs($"Search Stores for \"{SongRow.Escape(_text)}\"", TextType.Bright, selected);

        public override Sprite GetIcon() => null;

        public override void PrimaryButtonClick() => SongBrowserMenu.OpenBrowser(_text);
    }
}
