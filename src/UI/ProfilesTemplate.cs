// Adapted from YargNetplay (src/UI/ProfilesTemplate.cs), https://github.com/Johnnycyan/YargNetplay, MIT License.
// Changed: the layout is detected at runtime instead of with a compile-time define, and YARG types that only one
// layout has are looked up by name, so one DLL works with both.

using System;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace YargSongBrowser.UI
{
    /// <summary>
    /// The parts of YARG's Profiles page that <see cref="SongBrowserPage"/> clones, over both layouts of that page. Up
    /// to v0.15.0 it is a profile list beside a sidebar (ProfileListMenu, ProfileSidebar) with buttons along the
    /// sidebar's bottom. Newer nightlies (ProfilesMenu, ProfileCenterPane) add header tabs, a binding set filter and
    /// pane, and a tooltip pane on the right, and the buttons only live in the binding set pane.
    /// </summary>
    internal sealed class ProfilesTemplate
    {
        private const string PrefabField = "_profileViewPrefab";
        private const string HeaderPrefabField = "_profileListHeaderPrefab";

        /// <summary>True for the newer nightly layout (ProfilesMenu).</summary>
        public readonly bool Tabbed;
        public string Header => Tabbed ? "HeaderWithTabs" : "GenericHeader";
        public string List => Tabbed ? "LeftPane/List" : "Background/Profiles";
        public string Sidebar => Tabbed ? "Center Pane/Profile Center Pane/Contents" : "Sidebar/Contents";
        public string ListContent => List + "/Viewport/Content";

        private ProfilesTemplate(bool tabbed) => Tabbed = tabbed;

        public static ProfilesTemplate For(GameObject page) => new ProfilesTemplate(page.transform.Find("HeaderWithTabs") != null);

        /// <summary>The Profiles page's own logic component (ProfileListMenu or ProfilesMenu).</summary>
        public static Component FindMenu(GameObject page) => page
            .GetComponents<MonoBehaviour>()
            .FirstOrDefault(c => c != null && c.GetType().GetField(PrefabField,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic) != null);

        /// <summary>
        /// Takes the page's row and list header prefabs, then removes the page's own logic and the parts the Song
        /// Browser page has no use for, keeping the visuals laid out like the old two-pane page.
        /// </summary>
        public (GameObject Row, GameObject Header) Strip(GameObject page)
        {
            var menu = FindMenu(page) ?? throw new InvalidOperationException("Profiles page logic not found");
            var row = (GameObject) HarmonyLib.AccessTools.Field(menu.GetType(), PrefabField).GetValue(menu);
            var header = (GameObject) HarmonyLib.AccessTools.Field(menu.GetType(), HeaderPrefabField).GetValue(menu);

            Object.DestroyImmediate(menu);
            DestroyAll(page, "YARG.Menu.ProfileList.ProfileCenterPane");
            DestroyAll(page, "YARG.Menu.ProfileList.ProfileSidebar");
            var root = page.transform;
            Remove(root, "HighwayConfigurationMenu");

            if (Tabbed)
            {
                foreach (var path in new[] { Header + "/Tabs", Header + "/Add Profile Buttons", Header + "/Import Binding Set", "LeftPane/Filter Pane", Sidebar + "/Header/Overview" })
                    Hide(root, path);

                // Bring the buttons back to the bottom of the profile pane, across its width, with the options
                // scrolling above them.
                var contents = root.Find(Sidebar);
                var buttons = (RectTransform) root.Find("Center Pane/Binding Center Pane/Background/Contents/Buttons");
                if (contents != null && buttons != null)
                {
                    buttons.SetParent(contents, false);
                    buttons.gameObject.SetActive(true);
                    buttons.anchorMin = Vector2.zero;
                    buttons.anchorMax = Vector2.right;
                    buttons.pivot = new Vector2(0.5f, 0f);
                    buttons.anchoredPosition = Vector2.zero;
                    buttons.sizeDelta = new Vector2(0f, buttons.sizeDelta.y);
                    var scroll = (RectTransform) contents.Find("ScrollView");
                    if (scroll != null) scroll.offsetMin = new Vector2(scroll.offsetMin.x, buttons.sizeDelta.y);
                }
                Remove(root, "Center Pane/Binding Center Pane");
                Remove(root, "DummyControllerRecordDialog");

                // The tooltips would describe profile settings, not ours. Without them the right pane is empty, so
                // give its width to the list and the sidebar.
                var right = (RectTransform) root.Find("RightPane");
                if (right != null)
                {
                    float width = right.sizeDelta.x;
                    Object.DestroyImmediate(right.gameObject);
                    if (root.Find("Center Pane") is RectTransform center) center.anchoredPosition += new Vector2(width, 0f);
                    if (root.Find("LeftPane") is RectTransform left) left.sizeDelta += new Vector2(width, 0f);
                }
                StripTooltips(page);
                DestroyAll(page, "YARG.Menu.Tooltips.TooltipCoordinator");
            }
            else
            {
                Hide(root, Header + "/Add Profile");
                Hide(root, Header + "/Add Bot");
            }
            return (row, header);
        }

        /// <summary>Removes tooltip triggers, which would look for the tooltip pane this page doesn't have.</summary>
        public static void StripTooltips(GameObject root) => DestroyAll(root, "YARG.Menu.Tooltips.TooltipTrigger");

        /// <summary>Destroys every component of a YARG type named by string; nothing if this YARG has no such type.</summary>
        private static void DestroyAll(GameObject root, string typeName)
        {
            var type = Type.GetType(typeName + ", Assembly-CSharp", false);
            if (type == null) return;
            foreach (var component in root.GetComponentsInChildren(type, true))
                Object.DestroyImmediate(component);
        }

        private static void Hide(Transform root, string path)
        {
            var child = root.Find(path);
            if (child != null) child.gameObject.SetActive(false);
        }

        private static void Remove(Transform root, string path)
        {
            var child = root.Find(path);
            if (child != null) Object.DestroyImmediate(child.gameObject);
        }
    }
}
