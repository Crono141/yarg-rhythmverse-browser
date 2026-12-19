using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;
using YARG.Menu.Common;
using YARG.Menu.Navigation;

namespace YargSongBrowser.UI.Library
{
    /// <summary>
    /// The page's popup menu: YARG's own popup (the music library's "More Options" box), driven by a plugin subclass of
    /// YARG's <c>PopupMenu</c>. It lists whatever <see cref="Show"/> is given: the sorts (Blue), the parts filter (Blue,
    /// hold), or More Options (Orange) with the browser's settings.
    /// </summary>
    internal sealed class BrowserPopup : PopupMenu
    {
        public readonly struct Item
        {
            public readonly string Text;
            public readonly Action Action;
            /// <summary>Marked as the current choice (YARG's in-use check).</summary>
            public readonly bool Current;
            /// <summary>Closes the popup after running; false keeps it open (toggles).</summary>
            public readonly bool Close;

            public Item(string text, Action action, bool current = false, bool close = true)
            {
                Text = text;
                Action = action;
                Current = current;
                Close = close;
            }
        }

        private string _header;
        private Func<IReadOnlyList<Item>> _items;
        private Action _onBack;

        protected override string ItemKeyRoot => "Menu.MusicLibrary.Popup.Item";

        /// <summary>Copies the popup's serialized parts from the music library's popup component; call before it's destroyed.</summary>
        public void TakeFieldsFrom(Component libraryPopup)
        {
            foreach (var name in new[] { "_menuItemPrefab", "_header", "_headerText", "_container", "_navGroup" })
            {
                var field = AccessTools.Field(typeof(PopupMenu), name);
                field.SetValue(this, field.GetValue(libraryPopup));
            }
        }

        /// <summary>Opens the popup with a header and items; the items are read again whenever a toggle changes one.</summary>
        public void Show(string header, Func<IReadOnlyList<Item>> items, Action onBack = null)
        {
            _header = header;
            _items = items;
            _onBack = onBack;
            if (IsOpen) Rebuild();
            else Open();
        }

        protected override void OnOpened() => Rebuild();

        /// <param name="keepSelection">After a toggle: stay on the same item instead of YARG's jump back to the first.</param>
        private void Rebuild(bool keepSelection = false)
        {
            int? selected = keepSelection ? NavGroup.SelectedIndex : null;
            BeforeItems();
            SetHeader(_header);
            var items = _items?.Invoke() ?? Array.Empty<Item>();
            foreach (var item in items)
            {
                var captured = item;
                CreateItemUnlocalized(item.Text, (UnityAction) (() => Run(captured)), item.Current);
            }
            AfterItems();
            if (selected is int index && NavGroup.Count > 0)
                NavGroup.SelectAt(Math.Min(index, NavGroup.Count - 1), SelectionOrigin.Programmatically);
        }

        /// <summary>An item that closes the popup closes it first, so whatever it opens (a folder picker) comes after.</summary>
        private void Run(Item item)
        {
            var itemsBefore = _items;
            if (item.Close)
            {
                _onBack = null;
                Close();
            }
            try
            {
                item.Action?.Invoke();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Popup item \"{item.Text}\" failed: {e}");
            }
            if (!item.Close && IsOpen) Rebuild(keepSelection: _items == itemsBefore);
        }

        /// <summary>Red: runs the popup's back action (the parts popup applies its choices), then closes.</summary>
        protected override void Back()
        {
            var onBack = _onBack;
            _onBack = null;
            Close();
            try { onBack?.Invoke(); }
            catch (Exception e) { Plugin.Log.LogError($"Popup back action failed: {e}"); }
        }
    }
}
