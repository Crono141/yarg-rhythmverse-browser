// Adapted from YargNetplay (src/UI/MainMenuButton.cs), https://github.com/Johnnycyan/YargNetplay, MIT License.
// Changed: the patch is applied by hand after checking its target, and the entry goes after YargNetplay's "Online"
// entry when that plugin is installed too.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using YARG.Localization;
using YARG.Menu;
using YARG.Menu.Main;
using YARG.Menu.Navigation;
using Object = UnityEngine.Object;

namespace YargSongBrowser.UI
{
    /// <summary>
    /// Adds a "Song Browser" entry to the main menu by cloning the real Quickplay entry, so it gets the same prefab,
    /// font, hover and selection visuals and controller navigation. Postfix on <c>MainMenu.Start</c>, which runs each
    /// time the menu scene loads.
    /// </summary>
    internal static class MenuEntry
    {
        public const string Label = "Song Browser";

        /// <summary>Patches MainMenu.Start. False (and logged) if this YARG has no such method.</summary>
        public static bool Install(Harmony harmony)
        {
            var start = AccessTools.Method("YARG.Menu.Main.MainMenu:Start");
            if (start == null)
            {
                Plugin.Log.LogWarning("MainMenu.Start not found; the Song Browser menu entry is off.");
                return false;
            }
            harmony.Patch(start, postfix: new HarmonyMethod(typeof(MenuEntry), nameof(Postfix)));

            // The page is built as each menu scene's MenuManager starts, before it opens anything: after a song YARG
            // goes straight back to Quickplay, so the main menu never starts and the postfix above never runs.
            var managerStart = AccessTools.Method("YARG.Menu.MenuManager:Start");
            if (managerStart != null)
                harmony.Patch(managerStart, prefix: new HarmonyMethod(typeof(MenuEntry), nameof(ManagerStartPrefix)));
            else
                Plugin.Log.LogWarning("MenuManager.Start not found; the Song Browser page is built when first opened.");
            return true;
        }

        private static void ManagerStartPrefix()
        {
            try
            {
                BuildPage();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Could not build the Song Browser page: {e}");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BuildPage()
        {
            if (MenuManager.Instance != null) Library.SongBrowserMenu.Create(MenuManager.Instance);
        }

        private static void Postfix(object __instance)
        {
            try
            {
                AddPageAndEntry(__instance);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Could not add the Song Browser page: {e}");
            }

            if (Plugin.DumpMenus.Value)
            {
                try { HierarchyDump.DumpMenus(); }
                catch (Exception e) { Plugin.Log.LogWarning($"Menu dump failed: {e}"); }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AddPageAndEntry(object instance)
        {
            if (!Library.SongBrowserMenu.Create(MenuManager.Instance)) return;
            // Since 1.7.0 the way in is Quickplay (More Options, and the Search Stores row). The main menu only gets an
            // entry, half height, when that couldn't be hooked (a YARG update), so the browser is never out of reach.
            if (QuickplayHooks.MoreOptionsActive) return;
            Inject((MainMenu) instance);
        }

        private static readonly AccessTools.FieldRef<NavigatableButton, Button.ButtonClickedEvent> OnClick =
            AccessTools.FieldRefAccess<NavigatableButton, Button.ButtonClickedEvent>("_onClick");

        private static readonly AccessTools.FieldRef<NavigatableBehaviour, GameObject> SelectedVisual =
            AccessTools.FieldRefAccess<NavigatableBehaviour, GameObject>("_selectedVisual");

        private static readonly AccessTools.FieldRef<NavigationGroup, List<NavigatableBehaviour>> Navigatables =
            AccessTools.FieldRefAccess<NavigationGroup, List<NavigatableBehaviour>>("_navigatables");

        private static readonly AccessTools.FieldRef<NavigationTextColorizer, Color[]> DefaultColors =
            AccessTools.FieldRefAccess<NavigationTextColorizer, Color[]>("_defaultColors");

        private static void Inject(MainMenu menu)
        {
            var buttons = menu.GetComponentsInChildren<NavigatableButton>(true);
            if (buttons.Any(b => b.gameObject.name == Label)) return;

            var quickplay = buttons.FirstOrDefault(IsQuickplay);
            if (quickplay == null)
            {
                Plugin.Log.LogWarning("Quickplay entry not found in the main menu; Song Browser entry not added.");
                return;
            }
            // After YargNetplay's "Online" entry if it's there, so the two plugins don't fight over the same slot.
            var after = buttons.FirstOrDefault(b => b.gameObject.name == "Online" && b.transform.parent == quickplay.transform.parent)
                        ?? quickplay;

            var clone = Object.Instantiate(quickplay.gameObject, quickplay.transform.parent);
            clone.name = Label;
            clone.transform.SetSiblingIndex(after.transform.GetSiblingIndex() + 1);

            // Persistent (serialized) listeners can't be removed, so replace the events outright.
            var nav = clone.GetComponent<NavigatableButton>();
            OnClick(nav) = new Button.ButtonClickedEvent();
            nav.SetOnClickEvent(() => MenuManager.Instance.PushMenu(Library.SongBrowserMenu.MenuId));
            foreach (var unityButton in clone.GetComponentsInChildren<Button>(true))
                unityButton.onClick = new Button.ButtonClickedEvent();

            // The label is localized by key; drop that so our text sticks.
            foreach (var localize in clone.GetComponentsInChildren<LocalizeText>(true))
                Object.DestroyImmediate(localize);

            // Copied while Quickplay may be highlighted: take the unselected text color from the entry below.
            var parent = quickplay.transform.parent;
            int belowIndex = clone.transform.GetSiblingIndex() + 1;
            var below = belowIndex < parent.childCount ? parent.GetChild(belowIndex) : null;
            var belowText = below != null ? below.GetComponentInChildren<TMP_Text>(true) : null;
            foreach (var text in clone.GetComponentsInChildren<TMP_Text>(true))
            {
                text.text = Label;
                if (belowText != null) text.color = belowText.color;
            }
            // The colorizer saved the copied (highlighted) color as its unselected one when the clone woke up, and
            // would put it back on every deselect. Reset it from the entry below's colorizer.
            var colorizer = clone.GetComponent<NavigationTextColorizer>();
            var belowColorizer = below != null ? below.GetComponent<NavigationTextColorizer>() : null;
            if (colorizer != null && belowColorizer != null)
            {
                var defaults = DefaultColors(colorizer);
                var belowDefaults = DefaultColors(belowColorizer);
                if (defaults != null && belowDefaults != null && belowDefaults.Length > 0)
                    for (int i = 0; i < defaults.Length; i++) defaults[i] = belowDefaults[0];
            }

            // Small: with YargNetplay's Online entry the main menu was too tall for the screen (Crono141, 2026-12-21).
            foreach (var text in clone.GetComponentsInChildren<TMP_Text>(true))
            {
                text.enableAutoSizing = false;
                text.fontSize *= 0.5f;
            }
            var layout = clone.GetComponent<LayoutElement>();
            if (layout != null)
            {
                if (layout.preferredHeight > 0) layout.preferredHeight *= 0.5f;
                if (layout.minHeight > 0) layout.minHeight *= 0.5f;
            }
            else if (clone.transform is RectTransform rect)
            {
                rect.sizeDelta = new Vector2(rect.sizeDelta.x, rect.sizeDelta.y * 0.5f);
            }

            var badges = clone.transform.Find("Badge Container");
            if (badges != null) badges.gameObject.SetActive(false);

            // Copied while Quickplay may be selected; start unselected.
            var visual = SelectedVisual(nav);
            if (visual != null) visual.SetActive(false);

            // Register for keyboard and controller navigation in the same place.
            var group = quickplay.NavigationGroup;
            if (group != null)
            {
                group.AddNavigatable(nav);
                var list = Navigatables(group);
                list.Remove(nav);
                int at = list.IndexOf(after);
                list.Insert(at < 0 ? list.Count : at + 1, nav);
            }
            Plugin.Log.LogInfo("Song Browser entry added to the main menu (Quickplay's More Options couldn't be hooked).");
        }

        private static bool IsQuickplay(NavigatableButton button)
        {
            UnityEventBase ev = OnClick(button);
            for (int i = 0; i < ev.GetPersistentEventCount(); i++)
            {
                if (ev.GetPersistentMethodName(i) == nameof(MainMenu.QuickPlay)) return true;
            }
            return false;
        }
    }
}
