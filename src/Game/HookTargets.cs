using System.Collections.Generic;

namespace YargSongBrowser.Game
{
    internal enum MemberKind { Type, Field, Property, Method }

    /// <summary>
    /// One YARG type or member the plugin depends on. <see cref="Type"/> may list alternatives separated by '|'
    /// when stable and nightly name the same thing differently; any one of them satisfies the target.
    /// </summary>
    internal sealed class HookTarget
    {
        public readonly string Feature;
        public readonly string Type;
        public readonly string Member;
        public readonly MemberKind Kind;

        public HookTarget(string feature, string type, string member, MemberKind kind)
        {
            Feature = feature;
            Type = type;
            Member = member;
            Kind = kind;
        }

        public override string ToString() => Kind == MemberKind.Type ? Type : $"{Type}.{Member}";
    }

    /// <summary>
    /// Every YARG internal this plugin reads, reflects on or patches, grouped by the feature that needs it.
    /// docs/HOOKS.md explains each one. This file references neither Unity nor YARG, so the same list is checked
    /// in game at startup (<see cref="HookChecker"/>) and offline against an install's DLLs (tools/HookAudit).
    ///
    /// When a YARG update breaks the plugin, run the audit first: it names what moved. Names here are strings
    /// because the compiler can't see private members; keep this list in sync with the code that uses them.
    /// </summary>
    internal static class HookTargets
    {
        /// <summary>Phase 0: version, library size and paths, read from public members.</summary>
        public const string Startup = "Startup";
        /// <summary>Phase 3: making downloaded songs appear in the music library.</summary>
        public const string Library = "Library";
        /// <summary>Phase 4: the Song Browser page and its main-menu entry.</summary>
        public const string BrowsePage = "BrowsePage";
        /// <summary>The download folder setting: YARG's folder picker and song folders.</summary>
        public const string DownloadFolder = "DownloadFolder";
        /// <summary>YARG's toasts, for download notifications.</summary>
        public const string Toasts = "Toasts";

        private const string MenuManager = "YARG.Menu.MenuManager";
        private const string Navigation = "YARG.Menu.Navigation.";

        public static readonly IReadOnlyList<HookTarget> All = new[]
        {
            // ---- Startup (public API; Phase 0 logs these)
            new HookTarget(Startup, "YARG.GlobalVariables", "CurrentVersion", MemberKind.Property),
            new HookTarget(Startup, "YARG.GlobalVariables", "CurrentScene", MemberKind.Property),
            new HookTarget(Startup, "YARG.LoadingScreen", "IsActive", MemberKind.Property),
            new HookTarget(Startup, "YARG.Song.SongContainer", "Count", MemberKind.Property),
            new HookTarget(Startup, "YARG.Helpers.PathHelper", "PersistentDataPath", MemberKind.Property),
            new HookTarget(Startup, "YARG.Settings.SettingsManager", "Settings", MemberKind.Property),

            // ---- Library: in-memory add (YargNetplay's ReceivedLibrary pattern) and the rescan fallback
            new HookTarget(Library, "YARG.Menu.MusicLibrary.SongSorting", "SortEntries", MemberKind.Method),
            new HookTarget(Library, "YARG.Core.Song.SongCache", "Entries", MemberKind.Field),
            new HookTarget(Library, "YARG.Core.Song.Cache.CacheHandler", "RunScan", MemberKind.Method),
            new HookTarget(Library, "YARG.Core.Song.SngEntry", "ProcessNewEntry", MemberKind.Method),
            new HookTarget(Library, "YARG.Song.SongContainer", "SongsByHash", MemberKind.Property),
            new HookTarget(Library, "YARG.Song.SongContainer", "RequestContainerRefresh", MemberKind.Method),
            new HookTarget(Library, "YARG.Song.SongContainer", "RunRefresh", MemberKind.Method),
            new HookTarget(Library, "YARG.Menu.MusicLibrary.MusicLibraryMenu", "OnEnable", MemberKind.Method),
            new HookTarget(Library, "YARG.Menu.MusicLibrary.MusicLibraryMenu", "SetReload", MemberKind.Method),
            new HookTarget(Library, "YARG.Menu.MusicLibrary.MusicLibraryMenu", "RefreshAndReselect", MemberKind.Method),
            new HookTarget(Library, "YARG.Settings.SettingsManager", "SaveSettings", MemberKind.Method),

            // ---- BrowsePage: a page cloned from Profiles and registered with MenuManager (YargNetplay's OnlinePage)
            new HookTarget(BrowsePage, MenuManager, "_menus", MemberKind.Field),
            new HookTarget(BrowsePage, MenuManager, "_openMenus", MemberKind.Field),
            new HookTarget(BrowsePage, MenuManager, "PushMenu", MemberKind.Method),
            new HookTarget(BrowsePage, MenuManager, "PopMenu", MemberKind.Method),
            new HookTarget(BrowsePage, "YARG.Menu.MenuObject", "<Menu>k__BackingField", MemberKind.Field),
            new HookTarget(BrowsePage, "YARG.Menu.Main.MainMenu", "Start", MemberKind.Method),
            new HookTarget(BrowsePage, "YARG.Menu.Main.MainMenu", "QuickPlay", MemberKind.Method),
            // Profiles page: ProfileListMenu up to v0.15.0, ProfilesMenu in newer nightlies.
            new HookTarget(BrowsePage, "YARG.Menu.ProfileList.ProfileListMenu|YARG.Menu.ProfileList.ProfilesMenu", "_profileViewPrefab", MemberKind.Field),
            new HookTarget(BrowsePage, "YARG.Menu.ProfileList.ProfileListMenu|YARG.Menu.ProfileList.ProfilesMenu", "_profileListHeaderPrefab", MemberKind.Field),
            new HookTarget(BrowsePage, "YARG.Menu.ProfileList.ProfileView", null, MemberKind.Type),
            new HookTarget(BrowsePage, Navigation + "NavigatableBehaviour", "_selectedVisual", MemberKind.Field),
            new HookTarget(BrowsePage, Navigation + "NavigatableBehaviour", "_selectOnClick", MemberKind.Field),
            new HookTarget(BrowsePage, Navigation + "NavigatableButton", "_onClick", MemberKind.Field),
            new HookTarget(BrowsePage, Navigation + "NavigationGroup", "_navigatables", MemberKind.Field),
            new HookTarget(BrowsePage, Navigation + "NavigationTextColorizer", "_defaultColors", MemberKind.Field),
            new HookTarget(BrowsePage, Navigation + "Navigator", "PushScheme", MemberKind.Method),
            new HookTarget(BrowsePage, Navigation + "Navigator", "PopScheme", MemberKind.Method),
            new HookTarget(BrowsePage, Navigation + "NavigationScheme+Entry", null, MemberKind.Type),
            new HookTarget(BrowsePage, Navigation + "NavigatableBehaviour", "OnSelectionChanged", MemberKind.Method),
            new HookTarget(BrowsePage, Navigation + "NavigatableBehaviour", "Confirm", MemberKind.Method),
            new HookTarget(BrowsePage, Navigation + "NavigationGroup", "SelectAt", MemberKind.Method),
            new HookTarget(BrowsePage, Navigation + "NavigationGroup", "SelectedIndex", MemberKind.Property),
            new HookTarget(BrowsePage, Navigation + "NavigationGroup", "SelectedBehaviour", MemberKind.Property),
            new HookTarget(BrowsePage, Navigation + "NavigationGroup", "ClearNavigatables", MemberKind.Method),
            new HookTarget(BrowsePage, "YARG.Menu.Persistent.DialogManager", "ShowRenameDialog", MemberKind.Method),
            new HookTarget(BrowsePage, "YARG.Localization.LocalizeText", null, MemberKind.Type),
            new HookTarget(BrowsePage, "YARG.Menu.MenuManager+Menu", "ProfileList", MemberKind.Field),
            new HookTarget(BrowsePage, "YARG.Menu.ColoredButton", "OnClick", MemberKind.Property),
            new HookTarget(BrowsePage, "YARG.Menu.ColoredButton", "Text", MemberKind.Property),
            new HookTarget(BrowsePage, "YARG.Menu.ColoredButton", "SetBackgroundAndTextColor", MemberKind.Method),
            new HookTarget(BrowsePage, "YARG.Menu.Data.MenuData", "Colors", MemberKind.Property),

            // ---- DownloadFolder: the folder setting on the Song Browser page
            new HookTarget(DownloadFolder, "YARG.Helpers.FileExplorerHelper", "OpenChooseFolder", MemberKind.Method),
            new HookTarget(DownloadFolder, "YARG.Helpers.FileExplorerHelper", "OpenFolder", MemberKind.Method),
            new HookTarget(DownloadFolder, "YARG.Helpers.PathHelper", "SetlistPath", MemberKind.Property),
            new HookTarget(DownloadFolder, "YARG.Settings.SettingsManager", "SaveSettings", MemberKind.Method),

            // ---- Toasts
            new HookTarget(Toasts, "YARG.Menu.Persistent.ToastManager", "ToastInformation", MemberKind.Method),
            new HookTarget(Toasts, "YARG.Menu.Persistent.ToastManager", "ToastSuccess", MemberKind.Method),
            new HookTarget(Toasts, "YARG.Menu.Persistent.ToastManager", "ToastWarning", MemberKind.Method),
            new HookTarget(Toasts, "YARG.Menu.Persistent.ToastManager", "ToastError", MemberKind.Method),
        };
    }
}
