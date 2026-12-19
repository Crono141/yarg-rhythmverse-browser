using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;
using YARG.Menu.Common;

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
        public void Show(string header, Func<IReadOnlyList<Item>> items)
        {
            _header = header;
            _items = items;
            if (IsOpen) Rebuild();
            else Open();
        }

        protected override void OnOpened() => Rebuild();

        private void Rebuild()
        {
            BeforeItems();
            SetHeader(_header);
            var items = _items?.Invoke() ?? Array.Empty<Item>();
            foreach (var item in items)
            {
                var captured = item;
                CreateItemUnlocalized(item.Text, (UnityAction) (() => Run(captured)), item.Current);
            }
            AfterItems();
        }

        private void Run(Item item)
        {
            try
            {
                item.Action?.Invoke();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Popup item \"{item.Text}\" failed: {e}");
            }
            if (item.Close) Close();
            else if (IsOpen) Rebuild();
        }
    }
}
