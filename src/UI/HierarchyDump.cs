// Adapted from YargNetplay (src/UI/HierarchyDump.cs), https://github.com/Johnnycyan/YargNetplay, MIT License.

using System.IO;
using System.Linq;
using System.Text;
using BepInEx;
using UnityEngine;
using YARG.Menu;

namespace YargSongBrowser.UI
{
    /// <summary>
    /// Dev aid: writes YARG's menu hierarchy (names, components, rects) to BepInEx/song-browser-menu-dump.txt, so
    /// the Profiles page paths the Song Browser page clones can be checked against a player's exact YARG build.
    /// Switched on by <c>[Debug] DumpMenus</c> in the plugin's config.
    /// </summary>
    internal static class HierarchyDump
    {
        public const string FileName = "song-browser-menu-dump.txt";

        public static void DumpMenus()
        {
            var sb = new StringBuilder();
            foreach (var menu in Object.FindObjectsByType<MenuObject>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                sb.AppendLine($"===== MenuObject {menu.Menu} ({menu.name}) parent={menu.transform.parent?.name}");
                Dump(menu.transform, 0, sb, 6);
            }

            var page = Object.FindObjectsByType<MenuObject>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .FirstOrDefault(m => m.Menu == MenuManager.Menu.ProfileList);
            var profiles = page != null ? ProfilesTemplate.FindMenu(page.gameObject) : null;
            if (profiles != null)
            {
                var template = ProfilesTemplate.For(page.gameObject);
                sb.AppendLine($"===== Profiles page: {profiles.GetType().FullName}, tabbed layout: {template.Tabbed}");
                foreach (var name in new[] { "_profileViewPrefab", "_profileListHeaderPrefab" })
                {
                    var prefab = (GameObject) HarmonyLib.AccessTools.Field(profiles.GetType(), name).GetValue(profiles);
                    sb.AppendLine($"===== prefab {name}");
                    if (prefab != null) Dump(prefab.transform, 0, sb, 12);
                }
                // The sidebar the page is built from, whole (the menu dump above stops before its rows).
                var sidebar = page.transform.Find(template.Sidebar);
                sb.AppendLine("===== Profiles sidebar");
                if (sidebar != null) Dump(sidebar, 0, sb, 12);
            }

            DumpMusicLibrary(sb);

            var path = Path.Combine(Paths.BepInExRootPath, FileName);
            File.WriteAllText(path, sb.ToString());
            Plugin.Log.LogInfo("Menu hierarchy written to " + path);
        }

        /// <summary>
        /// The music library page in full, for the browser's music-library layout (docs/UI.md): its hierarchy, the song
        /// row prefab, and where each serialized field of its list and sidebar points.
        /// </summary>
        private static void DumpMusicLibrary(StringBuilder sb)
        {
            var library = Object.FindObjectsByType<MenuObject>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .FirstOrDefault(m => m.Menu.ToString() == "MusicLibrary");
            sb.AppendLine("===== Music library page (full)");
            if (library == null)
            {
                sb.AppendLine("not found");
                return;
            }
            Dump(library.transform, 0, sb, 14);

            foreach (var component in library.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (component == null) continue;
                string name = component.GetType().Name;
                if (name != "MusicLibraryMenu" && name != "Sidebar" && name != "SongSearchingField" && name != "MusicLibraryPopupMenu") continue;
                sb.AppendLine($"===== fields of {component.GetType().FullName} on {PathOf(component.transform, library.transform)}");
                for (var type = component.GetType(); type != null && type != typeof(MonoBehaviour); type = type.BaseType)
                {
                    foreach (var field in type.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic |
                                                         System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly))
                    {
                        object value;
                        try { value = field.GetValue(component); }
                        catch { continue; }
                        string shown = value switch
                        {
                            null => "null",
                            Component c when c != null => $"{c.GetType().Name} at {PathOf(c.transform, library.transform)}",
                            GameObject g when g != null => $"GameObject at {PathOf(g.transform, library.transform)}",
                            Object o when o != null => $"{o.GetType().Name} \"{o.name}\"",
                            string text => $"\"{text}\"",
                            _ when field.FieldType.IsPrimitive || field.FieldType.IsEnum => value.ToString(),
                            _ => null,
                        };
                        if (shown != null) sb.AppendLine($"  {type.Name}.{field.Name} ({field.FieldType.Name}) = {shown}");
                    }
                }

                // The song row and difficulty ring prefabs aren't in the page's hierarchy.
                foreach (var prefabField in new[] { "_viewObjectPrefab", "_difficultyRingPrefab" })
                {
                    for (var type = component.GetType(); type != null; type = type.BaseType)
                    {
                        var field = type.GetField(prefabField, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly);
                        if (field == null) continue;
                        var prefab = field.GetValue(component) switch { Component c => c.transform, GameObject g => g.transform, _ => null };
                        sb.AppendLine($"===== prefab {name}.{prefabField}");
                        if (prefab != null) Dump(prefab, 0, sb, 12);
                        break;
                    }
                }
            }
        }

        /// <summary>A transform's path below <paramref name="root"/>, or its full path if it is elsewhere (a prefab).</summary>
        private static string PathOf(Transform t, Transform root)
        {
            var parts = new System.Collections.Generic.List<string>();
            for (var x = t; x != null && x != root; x = x.parent) parts.Add(x.name);
            parts.Reverse();
            return parts.Count == 0 ? "(page root)" : string.Join("/", parts);
        }

        private static void Dump(Transform t, int depth, StringBuilder sb, int maxDepth)
        {
            var rt = t as RectTransform;
            string rect = rt != null
                ? $" rect={rt.rect.width:0}x{rt.rect.height:0} anchors=({rt.anchorMin.x:0.##},{rt.anchorMin.y:0.##})-({rt.anchorMax.x:0.##},{rt.anchorMax.y:0.##}) pos={rt.anchoredPosition}"
                : "";
            var comps = string.Join(",", t.GetComponents<Component>()
                .Where(c => c != null && !(c is Transform))
                .Select(c => c.GetType().Name));
            var text = t.GetComponent<TMPro.TMP_Text>();
            string label = text != null ? $" text=\"{text.text?.Replace("\n", " ")}\"" : "";
            sb.AppendLine($"{new string(' ', depth * 2)}{t.name}{(t.gameObject.activeSelf ? "" : " [inactive]")} [{comps}]{rect}{label}");
            if (depth >= maxDepth) return;
            foreach (Transform child in t) Dump(child, depth + 1, sb, maxDepth);
        }
    }
}
