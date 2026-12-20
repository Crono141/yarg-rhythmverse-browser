using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Menu.Data;
using YARG.Menu.ListMenu;
using YARG.Menu.MusicLibrary;
using Object = UnityEngine.Object;

namespace YargSongBrowser.UI.Library
{
    /// <summary>
    /// A column at the right of each song row with the chart's thanks (YARG's own favorite heart) and downloads (a
    /// small arrow drawn here), so charts of the same song can be compared at a glance, then the icon of the store the
    /// song is from (its website's own icon), as a search lists every store together (Crono141, 2026-12-20).
    ///
    /// YARG's list keeps a small pool of <c>SongView</c> rows and reuses them as it scrolls, so the column is added to
    /// each pooled row once, and <see cref="Sync"/> (every frame) refreshes a row's column when the row starts showing
    /// another item. Rows that aren't songs (section headers, the "more" row) hide it.
    /// </summary>
    internal sealed class StatsColumn
    {
        private const float Width = 280f;
        private const float IconSize = 26f;
        private const float StoreIconSize = 34f;

        private static readonly AccessTools.FieldRef<ViewObject<ViewType>, ViewType> ShownType =
            AccessTools.FieldRefAccess<ViewObject<ViewType>, ViewType>("ViewType");

        private readonly Sprite _heart;
        private readonly Sprite _arrow;
        private static readonly Dictionary<string, Sprite> StoreIcons = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        private readonly Dictionary<SongView, Cells> _cells = new Dictionary<SongView, Cells>();

        private sealed class Cells
        {
            public GameObject Root;
            public TextMeshProUGUI Thanks, Downloads;
            public Image ThanksIcon, DownloadsIcon, Store;
            public ViewType Shown;
            public bool ShownSelected;
        }

        /// <param name="rowPrefab">YARG's SongView prefab, for its filled favorite heart.</param>
        public StatsColumn(SongView rowPrefab)
        {
            _heart = AccessTools.Field(typeof(SongView), "_favouriteFilled")?.GetValue(rowPrefab) as Sprite;
            _arrow = DrawArrow();
        }

        /// <summary>Adds the column to new pooled rows and refreshes rows whose item changed. Main thread, every frame.</summary>
        public void Sync(IEnumerable<SongView> rows, ViewType selected)
        {
            foreach (var row in rows)
            {
                if (row == null) continue;
                if (!_cells.TryGetValue(row, out var cells))
                {
                    cells = Build(row);
                    _cells[row] = cells;
                }
                if (cells == null) continue;

                var shown = ShownType(row);
                bool isSelected = shown != null && shown == selected;
                if (shown == cells.Shown && isSelected == cells.ShownSelected) continue;
                cells.Shown = shown;
                cells.ShownSelected = isSelected;
                Show(cells, shown as SongRowType, isSelected);
            }
        }

        private static void Show(Cells cells, SongRowType row, bool selected)
        {
            cells.Root.SetActive(row != null);
            if (row == null) return;

            var color = selected ? MenuData.Colors.TrackSelectedSecondary : MenuData.Colors.TrackDefaultSecondary;
            cells.Thanks.text = Count(row.Song.Thanks);
            cells.Downloads.text = Count(row.Song.Downloads);
            cells.Thanks.color = cells.Downloads.color = color;
            cells.ThanksIcon.color = cells.DownloadsIcon.color = color;
            var store = StoreIcon(row.Song.Source);
            cells.Store.sprite = store;
            cells.Store.enabled = store != null;
        }

        /// <summary>A store's icon from the plugin's own resources (StoreIcons/&lt;source id&gt;.png); null if it has none.</summary>
        private static Sprite StoreIcon(string source)
        {
            if (string.IsNullOrEmpty(source)) return null;
            if (StoreIcons.TryGetValue(source, out var cached)) return cached;
            Sprite sprite = null;
            try
            {
                using (var stream = typeof(StatsColumn).Assembly.GetManifestResourceStream($"YargSongBrowser.StoreIcons.{source}.png"))
                {
                    if (stream != null)
                    {
                        var bytes = new byte[stream.Length];
                        int read = 0;
                        while (read < bytes.Length)
                        {
                            int n = stream.Read(bytes, read, bytes.Length - read);
                            if (n <= 0) break;
                            read += n;
                        }
                        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                        if (ImageConversion.LoadImage(texture, bytes))
                            sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Store icon for {source} not loaded: {e.Message}");
            }
            StoreIcons[source] = sprite;
            return sprite;
        }

        /// <summary>1234 as "1,234"; 12345 as "12.3K"; unknown as "-".</summary>
        public static string Count(long? value) => value switch
        {
            null => "-",
            >= 10_000 => (value.Value / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + "K",
            _ => value.Value.ToString("N0", CultureInfo.InvariantCulture),
        };

        private Cells Build(SongView row)
        {
            try
            {
                var container = row.transform.Find("Container");
                if (container == null) return null;
                var font = row.GetComponentInChildren<TextMeshProUGUI>(true);

                var root = new GameObject("Browser Stats", typeof(RectTransform));
                root.transform.SetParent(container, false);
                root.transform.SetAsLastSibling();
                var element = root.AddComponent<LayoutElement>();
                element.minWidth = element.preferredWidth = Width;
                element.flexibleWidth = 0;
                ((RectTransform) root.transform).sizeDelta = new Vector2(Width, 70f);
                var layout = root.AddComponent<HorizontalLayoutGroup>();
                layout.childAlignment = TextAnchor.MiddleRight;
                layout.spacing = 8;
                layout.childControlWidth = layout.childControlHeight = true;
                layout.childForceExpandWidth = layout.childForceExpandHeight = false;

                var cells = new Cells { Root = root };
                cells.ThanksIcon = Icon(root.transform, _heart);
                cells.Thanks = Number(root.transform, font);
                cells.DownloadsIcon = Icon(root.transform, _arrow);
                cells.Downloads = Number(root.transform, font);
                cells.Store = Icon(root.transform, null, StoreIconSize); // in its own colors, not tinted
                cells.Store.gameObject.SetActive(true);
                root.SetActive(false);
                return cells;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Couldn't add the thanks and downloads column to a row: {e.Message}");
                return null;
            }
        }

        private static Image Icon(Transform parent, Sprite sprite, float size = IconSize)
        {
            var go = new GameObject("Icon", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var image = go.AddComponent<Image>();
            image.sprite = sprite;
            image.preserveAspect = true;
            image.raycastTarget = false;
            var element = go.AddComponent<LayoutElement>();
            element.minWidth = element.preferredWidth = size;
            element.minHeight = element.preferredHeight = size;
            go.SetActive(sprite != null);
            return image;
        }

        private static TextMeshProUGUI Number(Transform parent, TextMeshProUGUI template)
        {
            var go = new GameObject("Count", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var text = go.AddComponent<TextMeshProUGUI>();
            if (template != null)
            {
                text.font = template.font;
                text.fontSharedMaterial = template.fontSharedMaterial;
            }
            text.fontSize = 26;
            text.alignment = TextAlignmentOptions.MidlineLeft;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.raycastTarget = false;
            var element = go.AddComponent<LayoutElement>();
            element.minWidth = element.preferredWidth = 72;
            return text;
        }

        /// <summary>A white "download" arrow (stem, head and a tray under it), antialiased, tinted by the Image's color.</summary>
        private static Sprite DrawArrow()
        {
            const int size = 64, samples = 4;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int hits = 0;
                for (int sy = 0; sy < samples; sy++)
                for (int sx = 0; sx < samples; sx++)
                {
                    float u = (x + (sx + 0.5f) / samples) / size, v = (y + (sy + 0.5f) / samples) / size; // v: 0 bottom, 1 top
                    if (InArrow(u, v)) hits++;
                }
                pixels[y * size + x] = new Color32(255, 255, 255, (byte) (255 * hits / (samples * samples)));
            }
            texture.SetPixels32(pixels);
            texture.Apply();
            return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);

            static bool InArrow(float u, float v)
            {
                bool stem = u > 0.42f && u < 0.58f && v > 0.42f && v < 0.94f;
                // Head: a triangle pointing down, tip at (0.5, 0.2), base from 0.18 to 0.82 at v = 0.5.
                bool head = v > 0.2f && v < 0.5f && Math.Abs(u - 0.5f) < (v - 0.2f) / 0.3f * 0.32f;
                bool tray = v > 0.04f && v < 0.12f && u > 0.1f && u < 0.9f;
                bool sides = v > 0.04f && v < 0.26f && ((u > 0.1f && u < 0.18f) || (u > 0.82f && u < 0.9f));
                return stem || head || tray || sides;
            }
        }

        /// <summary>When the page goes away: forget the rows (they're destroyed with it).</summary>
        public void Clear() => _cells.Clear();
    }
}
