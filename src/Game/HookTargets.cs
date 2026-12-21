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
        /// <summary>Marking and hiding songs the player's library already has.</summary>
        public const string LibraryMarks = "LibraryMarks";
        /// <summary>30-second previews played through YARG's audio engine.</summary>
        public const string Previews = "Previews";
        /// <summary>YARG's toasts, for download notifications.</summary>
        public const string Toasts = "Toasts";

        /// <summary>The plugin's own help-bar labels, added to YARG's translations. Without it they use YARG's own words.</summary>
        public const string Labels = "Labels";

        /// <summary>Reading files inside packed CONs, to give their songs music videos. Without it CONs get none.</summary>
        public const string ConVideos = "ConVideos";

        /// <summary>
        /// The Library screen's view of YARG's whole library (1.6.0): the songs' details and where they are. Without it
        /// the screen lists only downloads. Hiding and the moved-away filter ride on <see cref="Library"/>'s sort patch.
        /// </summary>
        public const string LibraryScreen = "LibraryScreen";

        /// <summary>
        /// The ways in from Quickplay (1.7.0): More Options' Download Songs and Manage Library, and the Search Stores
        /// row at the top of a search (src/UI/QuickplayHooks.cs). Without them the main menu gets a small entry.
        /// </summary>
        public const string Quickplay = "Quickplay";

        /// <summary>Play on the Library screen: the song set the way the music library does, then difficulty select.</summary>
        public const string PlaySong = "PlaySong";

        private const string MenuManager = "YARG.Menu.MenuManager";
        private const string Navigation = "YARG.Menu.Navigation.";
        private const string LIB = "YARG.Menu.MusicLibrary.";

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
            new HookTarget(Library, "YARG.Core.Song.SongEntry", "Hash", MemberKind.Property),
            new HookTarget(Library, "YARG.Core.Song.SongEntry", "ActualLocation", MemberKind.Property),
            new HookTarget(Library, "YARG.Settings.SettingsManager+SettingContainer", "UseFullDirectoryForPlaylists", MemberKind.Property),

            // ---- BrowsePage: the music library page cloned and driven by the plugin (nightly; docs/HOOKS.md)
            new HookTarget(BrowsePage, MenuManager, "_menus", MemberKind.Field),
            new HookTarget(BrowsePage, MenuManager, "PushMenu", MemberKind.Method),
            new HookTarget(BrowsePage, MenuManager, "PopMenu", MemberKind.Method),
            new HookTarget(BrowsePage, "YARG.Menu.MenuManager+Menu", "MusicLibrary", MemberKind.Field),
            new HookTarget(BrowsePage, "YARG.Menu.MenuObject", "<Menu>k__BackingField", MemberKind.Field),
            new HookTarget(BrowsePage, "YARG.Menu.Main.MainMenu", "Start", MemberKind.Method),
            new HookTarget(BrowsePage, "YARG.Menu.Main.MainMenu", "QuickPlay", MemberKind.Method),
            // Main-menu entry, cloned from Quickplay
            new HookTarget(BrowsePage, Navigation + "NavigatableBehaviour", "_selectedVisual", MemberKind.Field),
            new HookTarget(BrowsePage, Navigation + "NavigatableButton", "_onClick", MemberKind.Field),
            new HookTarget(BrowsePage, Navigation + "NavigationGroup", "_navigatables", MemberKind.Field),
            new HookTarget(BrowsePage, Navigation + "NavigationTextColorizer", "_defaultColors", MemberKind.Field),
            // The list: ListMenu<ViewType, SongView> and the fields the library page gives it
            new HookTarget(BrowsePage, "YARG.Menu.ListMenu.ListMenu`2", "_viewObjectPrefab", MemberKind.Field),
            new HookTarget(BrowsePage, "YARG.Menu.ListMenu.ListMenu`2", "_viewObjectParent", MemberKind.Field),
            new HookTarget(BrowsePage, "YARG.Menu.ListMenu.ListMenu`2", "_scrollbar", MemberKind.Field),
            new HookTarget(BrowsePage, "YARG.Menu.ListMenu.ListMenu`2", "RequestViewListUpdate", MemberKind.Method),
            new HookTarget(BrowsePage, "YARG.Menu.ListMenu.ListMenu`2", "SetIndexTo", MemberKind.Method),
            new HookTarget(BrowsePage, "YARG.Menu.ListMenu.ListMenu`2", "RefreshViewsObjects", MemberKind.Method),
            new HookTarget(BrowsePage, "YARG.Menu.ListMenu.ListMenu`2", "_viewObjects", MemberKind.Field),
            new HookTarget(BrowsePage, "YARG.Menu.ListMenu.ViewObject`1", "ViewType", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "SongView", "_favouriteFilled", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "ViewType", null, MemberKind.Type),
            new HookTarget(BrowsePage, LIB + "SongView", null, MemberKind.Type),
            new HookTarget(BrowsePage, LIB + "MusicLibraryMenu", "_sortInfoHeaderPrimaryText", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "MusicLibraryMenu", "_sortInfoHeaderSongCountText", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "MusicLibraryMenu", "_sortInfoHeaderStarCountText", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "MusicLibraryMenu", "_sortInfoHeaderFullComboContainer", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "MusicLibraryMenu", "_subHeader", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "MusicLibraryMenu", "_searchField", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "MusicLibraryMenu", "_sidebar", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "MusicLibraryMenu", "_popupMenu", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "MusicLibraryMenu", "_helpBarSpacer", MemberKind.Field),
            new HookTarget(BrowsePage, "YARG.Menu.Overshell.OvershellStrip", "JOIN_STRIP_HEIGHT", MemberKind.Field),
            new HookTarget(BrowsePage, "YARG.Menu.Persistent.HelpBar", null, MemberKind.Type),
            new HookTarget(BrowsePage, LIB + "SongSearchingField", "_focusBorder", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "SongSearchingField", "_focusBackground", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_album", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_source", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_charter", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_genre", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_subgenre", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_year", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_length", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_albumCover", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_albumCoverSmall", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_sourceBackground", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_charterBackground", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_contentRatingImage", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_contentRatingIcons", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_playButton", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_favoriteButton", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_difficultiesDisplay", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_albumTitleContainer", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_timeContainer", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_sourceContainer", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_charterContainer", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_genreContainer", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_genreSpacer", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_difficultyRingPrefab", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_difficultyRingsTopContainer", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "Sidebar", "_difficultyRingsBottomContainer", MemberKind.Field),
            new HookTarget(BrowsePage, LIB + "DifficultyRing", "SetInfo", MemberKind.Method),
            new HookTarget(BrowsePage, "YARG.Menu.Persistent.HelpBarButton", "SetInfoFromSchemeEntry", MemberKind.Method),
            new HookTarget(BrowsePage, "YARG.Menu.Persistent.HelpBarButton", "SetDefaultButtonState", MemberKind.Method),
            new HookTarget(BrowsePage, "YARG.Menu.Common.PopupMenu", "_menuItemPrefab", MemberKind.Field),
            new HookTarget(BrowsePage, "YARG.Menu.Common.PopupMenu", "_header", MemberKind.Field),
            new HookTarget(BrowsePage, "YARG.Menu.Common.PopupMenu", "_headerText", MemberKind.Field),
            new HookTarget(BrowsePage, "YARG.Menu.Common.PopupMenu", "_container", MemberKind.Field),
            new HookTarget(BrowsePage, "YARG.Menu.Common.PopupMenu", "_navGroup", MemberKind.Field),
            new HookTarget(BrowsePage, "YARG.Menu.Common.PopupMenu", "CreateItemUnlocalized", MemberKind.Method),
            new HookTarget(BrowsePage, "YARG.Song.SongSources", "SourceToIcon", MemberKind.Method),
            new HookTarget(BrowsePage, "YARG.Song.SongSources", "SourceToGameName", MemberKind.Method),
            new HookTarget(BrowsePage, "YARG.Helpers.TextColorer", "StyleString", MemberKind.Method),
            new HookTarget(BrowsePage, Navigation + "Navigator", "PushScheme", MemberKind.Method),
            new HookTarget(BrowsePage, Navigation + "Navigator", "RemoveScheme", MemberKind.Method),
            new HookTarget(BrowsePage, Navigation + "NavigationScheme+Entry", null, MemberKind.Type),
            new HookTarget(BrowsePage, "YARG.Localization.LocalizeText", null, MemberKind.Type),
            new HookTarget(BrowsePage, "YARG.Menu.Data.MenuData", "Colors", MemberKind.Property),

            // ---- DownloadFolder: the folder setting on the Song Browser page
            new HookTarget(DownloadFolder, "YARG.Helpers.FileExplorerHelper", "OpenChooseFolder", MemberKind.Method),
            new HookTarget(DownloadFolder, "YARG.Helpers.FileExplorerHelper", "OpenFolder", MemberKind.Method),
            new HookTarget(DownloadFolder, "YARG.Helpers.PathHelper", "SetlistPath", MemberKind.Property),
            new HookTarget(DownloadFolder, "YARG.Settings.SettingsManager", "SaveSettings", MemberKind.Method),

            // ---- LibraryMarks: the library's names, read when a rescan replaces the song list
            new HookTarget(LibraryMarks, "YARG.Song.SongContainer", "Songs", MemberKind.Property),
            new HookTarget(LibraryMarks, "YARG.Core.Song.SongEntry", "Name", MemberKind.Property),
            new HookTarget(LibraryMarks, "YARG.Core.Song.SongEntry", "Artist", MemberKind.Property),
            new HookTarget(LibraryMarks, "YARG.Core.Song.SongEntry", "Charter", MemberKind.Property),
            new HookTarget(LibraryMarks, "YARG.Core.Song.SortString", "Original", MemberKind.Property),

            // ---- Previews: Deezer clips played like the library's own preview (PreviewContext)
            new HookTarget(Previews, "YARG.Core.Audio.GlobalAudioHandler", "LoadCustomFile", MemberKind.Method),
            new HookTarget(Previews, "YARG.Core.Audio.StemMixer", "Length", MemberKind.Property),
            new HookTarget(Previews, "YARG.Core.Audio.StemMixer", "SetPosition", MemberKind.Method),
            new HookTarget(Previews, "YARG.Core.Audio.StemMixer", "FadeIn", MemberKind.Method),
            new HookTarget(Previews, "YARG.Core.Audio.StemMixer", "FadeOut", MemberKind.Method),
            new HookTarget(Previews, "YARG.Core.Audio.StemMixer", "Play", MemberKind.Method),
            new HookTarget(Previews, "YARG.Core.Audio.StemMixer", "Pause", MemberKind.Method),
            new HookTarget(Previews, "YARG.Settings.SettingsManager+SettingContainer", "PreviewVolume", MemberKind.Property),

            // ---- Toasts
            new HookTarget(Toasts, "YARG.Menu.Persistent.ToastManager", "ToastInformation", MemberKind.Method),
            new HookTarget(Toasts, "YARG.Menu.Persistent.ToastManager", "ToastSuccess", MemberKind.Method),
            new HookTarget(Toasts, "YARG.Menu.Persistent.ToastManager", "ToastWarning", MemberKind.Method),
            new HookTarget(Toasts, "YARG.Menu.Persistent.ToastManager", "ToastError", MemberKind.Method),
            // YARG's translation table, for the Downloads screen's help-bar labels.
            new HookTarget(Labels, "YARG.Localization.LocalizationManager", "_localizationMap", MemberKind.Field),
            // ---- LibraryScreen: YARG's whole library, read into the Library screen's lists (YargProbe.LibraryEntries)
            new HookTarget(LibraryScreen, "YARG.Song.SongContainer", "Songs", MemberKind.Property),
            new HookTarget(LibraryScreen, "YARG.Core.Song.SongEntry", "Hash", MemberKind.Property),
            new HookTarget(LibraryScreen, "YARG.Core.Song.SongEntry", "Name", MemberKind.Property),
            new HookTarget(LibraryScreen, "YARG.Core.Song.SongEntry", "Artist", MemberKind.Property),
            new HookTarget(LibraryScreen, "YARG.Core.Song.SongEntry", "Album", MemberKind.Property),
            new HookTarget(LibraryScreen, "YARG.Core.Song.SongEntry", "Charter", MemberKind.Property),
            new HookTarget(LibraryScreen, "YARG.Core.Song.SongEntry", "Genre", MemberKind.Property),
            new HookTarget(LibraryScreen, "YARG.Core.Song.SongEntry", "Source", MemberKind.Property),
            new HookTarget(LibraryScreen, "YARG.Core.Song.SongEntry", "Playlist", MemberKind.Property),
            new HookTarget(LibraryScreen, "YARG.Core.Song.SongEntry", "YearAsNumber", MemberKind.Property),
            new HookTarget(LibraryScreen, "YARG.Core.Song.SongEntry", "SongLengthMilliseconds", MemberKind.Property),
            new HookTarget(LibraryScreen, "YARG.Core.Song.SongEntry", "SubType", MemberKind.Property),
            new HookTarget(LibraryScreen, "YARG.Core.Song.SongEntry", "ActualLocation", MemberKind.Property),
            new HookTarget(LibraryScreen, "YARG.Core.Song.EntryType", null, MemberKind.Type),
            new HookTarget(LibraryScreen, "YARG.Core.Song.RBCONEntry", "SubName", MemberKind.Property),
            new HookTarget(LibraryScreen, "YARG.Core.Song.SortString", "Original", MemberKind.Property),
            // Where removed songs mustn't go, and taking an emptied download folder out of YARG's song folders.
            new HookTarget(LibraryScreen, "YARG.Settings.SettingsManager+SettingContainer", "SongFolders", MemberKind.Field),
            new HookTarget(LibraryScreen, "YARG.Settings.SettingsManager", "SaveSettings", MemberKind.Method),
            new HookTarget(LibraryScreen, "YARG.Helpers.PathHelper", "SetlistPath", MemberKind.Property),

            // ---- Quickplay: entries at the bottom of More Options, a row at the top of search results
            new HookTarget(Quickplay, LIB + "MusicLibraryPopupMenu", "CreateMainMenu", MemberKind.Method),
            new HookTarget(Quickplay, LIB + "MusicLibraryPopupMenu", "_musicLibrary", MemberKind.Field),
            new HookTarget(Quickplay, "YARG.Menu.Common.PopupMenu", "CreateItemUnlocalized", MemberKind.Method),
            new HookTarget(Quickplay, "YARG.Menu.Common.PopupMenu", "Close", MemberKind.Method),
            new HookTarget(Quickplay, LIB + "MusicLibraryMenu", "MenuState", MemberKind.Field),
            new HookTarget(Quickplay, LIB + "MenuState", "Library", MemberKind.Field),
            new HookTarget(Quickplay, LIB + "MusicLibraryMenu", "CreateViewList", MemberKind.Method),
            new HookTarget(Quickplay, LIB + "MusicLibraryMenu", "CalculateCategoryHeaderIndices", MemberKind.Method),
            new HookTarget(Quickplay, LIB + "MusicLibraryMenu", "_searchField", MemberKind.Field),
            new HookTarget(Quickplay, LIB + "SongSearchingField", "IsSearching", MemberKind.Property),
            new HookTarget(Quickplay, LIB + "SongSearchingField", "FullSearchQuery", MemberKind.Property),

            // ---- PlaySong: as the music library's SongViewType.PrimaryButtonClick (YargProbe.Play)
            new HookTarget(PlaySong, "YARG.GlobalVariables", "State", MemberKind.Field),
            new HookTarget(PlaySong, "YARG.PersistentState", "SetPlaybackSong", MemberKind.Method),
            new HookTarget(PlaySong, "YARG.PersistentState", "IsPractice", MemberKind.Field),
            new HookTarget(PlaySong, "YARG.PersistentState", "CurrentReplay", MemberKind.Field),
            new HookTarget(PlaySong, "YARG.PersistentState", "PlayingWithReplay", MemberKind.Field),
            new HookTarget(PlaySong, MenuManager + "+Menu", "DifficultySelect", MemberKind.Field),
            new HookTarget(PlaySong, MenuManager, "PushMenu", MemberKind.Method),
            // The page built for every menu scene, before YARG reopens Quickplay after a song.
            new HookTarget(BrowsePage, MenuManager, "Start", MemberKind.Method),
            // Back in Quickplay after the song, on that song.
            new HookTarget(PlaySong, LIB + "MusicLibraryMenu", "RequestGoToCurrentlyPlaying", MemberKind.Method),
            new HookTarget(PlaySong, LIB + "MusicLibraryMenu", "ResetMainLibraryIndex", MemberKind.Method),
            new HookTarget(PlaySong, LIB + "MusicLibraryMenu", "SetReload", MemberKind.Method),

            // YARG's own CON reader: the file list and a stream for one file (docs/VIDEOS.md, "CONs").
            new HookTarget(ConVideos, "YARG.Core.IO.CONFile", "TryParseListings", MemberKind.Method),
            new HookTarget(ConVideos, "YARG.Core.IO.CONFile", "FindListing", MemberKind.Method),
            new HookTarget(ConVideos, "YARG.Core.IO.CONFileStream", "CreateStream", MemberKind.Method),
        };
    }
}
