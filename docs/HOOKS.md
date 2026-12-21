# YARG hook points

Everything this plugin reads, patches or clones inside YARG, where it lives, and how it differs between YARG builds. Read this before writing UI or hook code. Update it in the same commit as any change to `src/Game/HookTargets.cs`.

## What was checked

| Build | Source | Binaries |
|---|---|---|
| Stable **v0.15.0** | YARG `f5bfbe69` (tag `v0.15.0`), YARG.Core `3beb94e` | `YARG_v0.15.0-Windows-x64.zip`, `YARG_Data/Managed` |
| Nightly **b4507** | (YARG-BleedingEdge, binaries only) | `YARG_b4507-Windows-x64.zip`, `YARG_Data/Managed` |
| Dev branch | YARG `8488e9ca` (2026-12-19), YARG.Core `143cf57` | none |

**Nightly is the main target** (Crono141's call, 2026-12-19): it has `RuntimeNavigatable` and `Navigator.PushTextInputScheme`, which make the browse page and the on-screen keyboard easier, and nightly players get YARG's newest fixes. Stable keeps building from the same DLL for as long as that costs little. Test on nightly first.

For both binaries, the plugin builds and `tools/HookAudit` finds all 39 targets in `src/Game/HookTargets.cs`. Facts marked *dev* come from the dev source; nightlies track dev, so they usually hold for b4507 too. Line numbers drift, so this file names files and members, not lines.

Prior art read for this: YargNetplay (`src/Game`, `src/UI`, MIT) and YARG-Setlist-Bridge (`src`, Unlicense), cloned in `reference/`.

## Re-checking after a YARG update

```bash
dotnet run --project tools/HookAudit -- "/path/to/YARG/installation/YARG_Data/Managed"
```

It prints every target as `ok` or `MISSING` and exits 1 if any is missing. In game, the plugin runs the same check once at startup and logs the result to `BepInEx/LogOutput.log` (`Hook check: ...`). Later phases switch off any feature with a missing target (see [Fail-soft wiring](#fail-soft-wiring)).

## Ground rules for touching YARG

- **Two ways to fail soft.** Code that names YARG types directly keeps them in `[MethodImpl(NoInlining)]` methods (`src/Game/YargProbe.cs`), so a renamed member throws a catchable `MissingMethodException` or `TypeLoadException` at the call site instead of breaking the caller (Setlist-Bridge's pattern). Private members and patch targets are looked up by string, listed once in `HookTargets.cs`, and checked before use.
- **Prefer public API and polling over patches.** Setlist-Bridge does everything by polling public members; YargNetplay patches only where nothing else works. Each Harmony patch here needs a reason recorded in this file.
- **Main thread only** for anything that touches YARG or Unity objects. Network and file work runs on the thread pool (`Task.Run` or `UniTask.RunOnThreadPool`), and results come back to the main thread (`UniTask.SwitchToMainThread`, or a queue that `Update` drains).
- **One DLL for nightly and stable, if possible.** YargNetplay builds one DLL per YARG channel with compile constants (`YARG_PROFILES_MENU`, `YARG_STATIC_SETLIST`), detected by searching `Assembly-CSharp.dll` for a string. This plugin targets `netstandard2.1` like Setlist-Bridge and, where stable and nightly differ, picks by type name at runtime, so one DLL serves both. Fall back to per-channel builds only if runtime detection gets unworkable.
- YargNetplay compiles `net472` against the game's own `mscorlib` (for `Span<T>`, which YARG.Core uses). The `netstandard2.1` reference pack already has `Span<T>`, and the build against v0.15.0 and b4507 passes, so we don't need that. Revisit if a YARG.Core signature with `Span<T>` fails to bind.

## Startup and scenes

| Item | Fact | Where |
|---|---|---|
| Version | `GlobalVariables.Instance.CurrentVersion` (string, e.g. `v0.15.0`), set in `SingletonAwake` | `Assets/Script/Persistent/GlobalVariables.cs` |
| Scenes | `enum SceneIndex { Persistent, Menu, Gameplay, Calibration, Score }`; `GlobalVariables.Instance.CurrentScene` | same file |
| Startup scan | `LoadingScreen.Start` runs localization, sources, genres, then `SongContainer.RunRefresh(quick: true)` behind the loading screen | `Assets/Script/Persistent/LoadingScreen.cs` |
| Loading done | `LoadingScreen.IsActive` (static) goes false when the startup work is done | same file |
| Menu scene | Loaded additively, and unloaded for gameplay. **It is rebuilt after every song**, so anything added to menus must be re-added each time it loads | `GlobalVariables.LoadScene` |

Phase 0 waits until it has seen the loading screen come and go before logging `SongContainer.Count`. Before that, the count is 0.

## Menus: `MenuManager`

`Assets/Script/Menu/MenuManager.cs`, `public class MenuManager : MonoSingleton<MenuManager>`, lives in the menu scene.

- **`enum Menu`**: stable has `None … History` (7 values after `None`); dev adds `Content, CareerList, Career, GameModes, VenueSelect, InstrumentSelect`. A plugin page uses an out-of-range cast. **YargNetplay already uses `(Menu) 4242`**; use a different value (e.g. `4343`) so both plugins can be installed together.
- **`private Dictionary<Menu, MenuObject> _menus`**: built in `SingletonAwake` from the `MenuObject` children. A plugin page is registered by adding to it (YargNetplay `OnlinePage.Create`).
- **`private readonly Stack<Menu> _openMenus`**: the open pages. YargNetplay reads it to know the top page (`NativeMenus.TopMenu`).
- **`PushMenu(Menu, bool setActiveImmediate = true)`**: hides the current page if the new one has `HideBelow`, pushes, activates. Throws `InvalidOperationException` for an unregistered menu. *Order differs*: stable activates the page and then pushes it; dev pushes first. A page's `OnEnable` must not depend on whether it is already on the stack.
- **`PopMenu()`**: never pops the last page; deactivates the top and reactivates the one below.
- *dev*: `PushMenu`/`PopMenu` also call `RefreshOvershell()`, which reads `MenuObject.SupportsOvershell` (dev only). A page cloned from Profiles inherits Profiles' value.
- **`MenuObject`** (`Assets/Script/Menu/MenuObject.cs`): `Menu { get; private set; }` is serialized through its backing field `<Menu>k__BackingField`, which is how a clone is given a new id. `HideBelow` defaults to true.

### Main-menu entry (YargNetplay `src/UI/MainMenuButton.cs`)

Harmony **postfix on `YARG.Menu.Main.MainMenu.Start`** (private), which runs on every menu-scene load. In it:

1. Create the page (below), then clone the Quickplay `NavigatableButton`, found by its persistent `_onClick` listener named `MainMenu.QuickPlay`.
2. Replace the clone's events outright (`NavigatableButton._onClick`, and every `Button.onClick`), because persistent listeners can't be removed. Then `SetOnClickEvent(() => MenuManager.Instance.PushMenu(id))`.
3. Destroy its `LocalizeText` components so the label text sticks. Reset `NavigationTextColorizer._defaultColors` and `NavigatableBehaviour._selectedVisual` from the entry below, since the clone may have been copied while highlighted. Hide `Badge Container`.
4. Add it to Quickplay's `NavigationGroup` and reorder `NavigationGroup._navigatables` so it sits right after Quickplay.

The main menu differs between versions (stable: Practice, Replays; dev: GameModes, Content), but Quickplay exists in both.

### A page cloned from YARG's Profiles page (YargNetplay `OnlinePage.cs`, `ProfilesTemplate.cs`; the browser's first layout, replaced by the music library clone below)

1. `Instantiate` the inactive `_menus[Menu.ProfileList]` object under the same parent, keep it inactive, rename it.
2. Take its row and header prefabs from the Profiles component: fields **`_profileViewPrefab`** and **`_profileListHeaderPrefab`**.
3. Destroy the Profiles component and its sidebar/pane components; strip `LocalizeText`, every `Button.onClick`, `NavigatableButton._onClick`, `Toggle`/`TMP_InputField`/`TMP_Dropdown` events.
4. Set `<Menu>k__BackingField` to the new id, add it to `_menus`, and add our own `MonoBehaviour` to build the page.

The Profiles page differs by version, so child paths differ:

| | v0.15.0 and older nightlies | Newer nightlies (b4378 on) |
|---|---|---|
| Component | `YARG.Menu.ProfileList.ProfileListMenu` | `YARG.Menu.ProfileList.ProfilesMenu` |
| Sidebar component | `ProfileSidebar` | `ProfileCenterPane` (+ `TooltipCoordinator`, `TooltipTrigger`) |
| Header | `GenericHeader` | `HeaderWithTabs` (hide `Tabs`, `Add Profile Buttons`, `Import Binding Set`) |
| List | `Background/Profiles` | `LeftPane/List` |
| Sidebar | `Sidebar/Contents` | `Center Pane/Profile Center Pane/Contents` |
| Extra removals | hide `Add Profile`, `Add Bot` | move `Buttons` out of `Binding Center Pane`, delete `RightPane`, `DummyControllerRecordDialog`, tooltips |

List content is `<List>/Viewport/Content`; its `NavigationGroup` is on `<List>`. Header text: `<Header>/Single Header Text`; back button: `<Header>/Button`. Rows are the row prefab with `ProfileView` destroyed and a `NavigatableBehaviour` subclass added (YargNetplay `OnlineRow`), reusing the prefab's selected visual through `_selectedVisual`; text at `Profile Name`, buttons at `Connect Group/Connect`, `Connect Group/Delete`. Sidebar buttons are `YARG.Menu.ColoredButton` (`Text`, `OnClick`, `EnableButton`, `DisableButton`, `SetBackgroundAndTextColor`).

The layout and child names here aren't in source: they are prefab data. YargNetplay's `HierarchyDump` (env `YARGNETPLAY_DUMP_MENUS=1`) writes them to `BepInEx/menu-dump.txt`. Port that dump before building Phase 4 and check paths on Crono141's build.

## Navigation (`Assets/Script/Menu/Navigation/`)

Controller, guitar, drums and keyboard all arrive as **`MenuAction`**s (`YARG.Core.Input`: `Green`, `Red`, `Yellow`, `Blue`, `Orange`, `Up`, `Down`, `Left`, `Right`, `Start`, `Select`, `Search`, `SelectArtist`), mapped per instrument by YARG. Using these is what makes the page work with every controller without new bindings.

- **`NavigatableBehaviour`** (abstract `MonoBehaviour`): `Selected`, `SetSelected(bool, SelectionOrigin)`, virtual `OnSelectionChanged(bool)`, virtual `Confirm()`. Private serialized `_selectOnHover`, `_selectOnClick`, `_selectedVisual`. Its `Awake` calls `_selectedVisual.SetActive`, so **a runtime-added subclass needs `_selectedVisual` set before `Awake`** (add it to an inactive object, set the field, then activate; YargNetplay `OnlinePage.AddRow`).
- **`NavigatableButton`** (sealed): `_onClick`, `Confirm()`, `SetOnClickEvent(UnityAction)`, `RemoveOnClickListeners()`.
- **`NavigationGroup`** (sealed `MonoBehaviour`): `AddNavigatable`, `RemoveNavigatable`, `ClearNavigatables`, `SelectFirst`, `SelectAt(int?)`, `SelectNext/SelectPrevious`, `ConfirmSelection`, `SelectedIndex`, `SelectedBehaviour`, `Count`, and the **`SelectionChanged`** event, which is the hook for "load the next page when the selection nears the end". Static `CurrentNavigationGroup` is the top of a group stack (`PushNavGroupToStack`, `RemoveNavGroupFromStack`).
- **`Navigator`** (`MonoSingleton`): a stack of `NavigationScheme`s; the top one gets input and drives the help bar. `PushScheme(scheme)` is **async and waits for an open dialog to close first**; `PopScheme()`. Pages push in `OnEnable` and pop in `OnDisable` (YargNetplay). *dev* adds `PushSchemeImmediate`, `PushTextInputScheme`, `RemoveScheme`, `PushInputBlocker()`. `Navigator.Instance.DisableMenuInputs` is set while the loading screen is up.
- **`NavigationScheme(List<Entry>, bool? allowsMusicPlayer, Action popCallback = null)`**; `Entry(MenuAction, localizationKey, Action handler, …, holdSeconds)`; ready-made `Entry.NavigateUp`, `NavigateDown`, `NavigateSelect`. Help-bar labels are **localization keys** (`Menu.Common.Confirm`, `Menu.Common.Back`); check what `Localize.Key` shows for a key that doesn't exist before using our own labels there.
- **`ScrollViewNavigationUpdater`** keeps the selected row scrolled into view.
- *dev only*: **`RuntimeNavigatable`** makes any GameObject navigatable at runtime (`Attach`, `AttachTextHighlight`), with YARG's own selection visuals. Usable on nightly; not on v0.15.0.

### Text entry

- **YARG has no on-screen keyboard.** Nothing under `Assets/Script/Menu` provides one (searched both versions). The music library's search (`SongSearchingField`) is a plain `TMP_InputField`.
- While a text field is focused, menu navigation is blocked: stable through a `TextFieldNavigationDisabler` component (pushes an empty scheme), dev inside `Navigator` itself (unless a scheme was pushed with `PushTextInputScheme`).
- Simplest text prompt: **`DialogManager.Instance.ShowRenameDialog(title, Action<string>)`** returns a `RenameDialog`; its private `_inputField` (`TMP_InputField`) can be prefilled (YargNetplay `NetplayDialogs.ShowTextInput`).
- With only a controller: a separate on-screen keyboard plugin (Crono141's, same author), a 3x3 grid driven by strum and frets, d-pad, or drum pads and cymbals. Design in **`docs/TEXT-INPUT.md`**, including which menu actions each instrument sends by default. (On Bazzite or SteamOS in Game Mode, Steam's own keyboard, Steam + X, also types into a focused field.)

## Song library: `SongContainer`

`Assets/Script/Song/SongContainer.cs`, `public static class SongContainer` (namespace `YARG.Song`).

| Member | v0.15.0 | dev / b4507 |
|---|---|---|
| `int Count` | yes | yes |
| `SongEntry[] Songs` | yes | yes |
| `IReadOnlyDictionary<HashWrapper, List<SongEntry>> SongsByHash` | yes | yes |
| `SongsByGuid`, `SongsByShortName`, `LibraryRevision`, `AggregateDrums` | **no** | yes |
| Sorted views `Titles`, `Artists`, `Albums`, `Genres`, `Charters`, `Sources`, `Instruments`, … | yes | yes |
| `UniTask RunRefresh(bool quick, LoadingContext context = null)` | yes | yes |
| `void RequestContainerRefresh()` | re-sorts | re-sorts, **but returns early when the library is empty** |

The handoff doc lists `SongsByGuid`; it is nightly only. Use `SongsByHash` for "In library" checks.

### How a scan works

`RunRefresh` scans `SettingsManager.Settings.SongFolders` plus `PathHelper.SetlistPath` on the thread pool with `CacheHandler.RunScan(quick, PathHelper.SongCachePath, PathHelper.BadSongsPath, …)`, which **writes `songcache.bin`**. Then it genrelizes, calls `SongSorting.SortEntries(_songCache, _sortedSongs)`, refills the containers and calls `MusicLibraryMenu.SetReload(MusicLibraryReloadState.Full)`. *dev* also remaps setlists and playlists to updated hashes and refreshes careers.

- `quick: true` (startup) **only reads `songcache.bin`** and falls back to a full scan only if the cache gives zero songs (`YARG.Core/Song/Cache/CacheHandler.cs`, `QuickScan`). So **a song copied into a song folder does not appear after a restart until the player runs a full rescan.** Phase 3 has to handle this itself (below).
- `quick: false` is the full scan that the music library's and Settings' "Refresh" buttons run (`MusicLibraryMenu`, `SongManagerHeader`). It walks every folder and can take a long time on a large library.
- Calling `RunRefresh` with a `LoadingContext` shows YARG's loading screen while it runs.

### Adding songs without a rescan (YargNetplay `src/Game/ReceivedLibrary.cs`, `ReceivedSongs.cs`)

- Harmony **prefix on `YARG.Menu.MusicLibrary.SongSorting.SortEntries(SongCache cache, SortedSongs sorted)`** (internal static, Assembly-CSharp). Every refresh and re-sort goes through it, so entries added to `cache.Entries` (`Dictionary<HashWrapper, List<SongEntry>>`, public field on `YARG.Core.Song.SongCache`) there appear in the library, survive rescans, and are never written to `songcache.bin`. The prefix first removes what it injected last time. It skips any hash the player already has, so the player's own copy wins.
- Trigger a re-sort with `SongContainer.RequestContainerRefresh()`, then `MusicLibraryMenu.SetReload(MusicLibraryReloadState.Full)`. If the library is on screen, also call `library.RefreshAndReselect(preserveSelectedIndex: true)`. Re-sorting a big library takes seconds on the main thread, so YargNetplay defers it until the library is next opened: a **prefix on `MusicLibraryMenu.OnEnable`** runs the pending re-sort.
- YargNetplay builds entries with **`YARG.Core.Song.SngEntry.ProcessNewEntry(in SngFile, in SngFileListing, FileInfo, ChartFormat, string defaultPlaylist)`**, a public static method on an *internal* class, called by reflection. It returns `ScanExpected<SngEntry>` (read `HasValue`, `Value`, `Error` by reflection). That only handles **`.sng` files**.

**Open question answered: CONs can't go through YargNetplay's add.** Its add takes `.sng` only, and its README says CON transfer isn't supported. Rock Band entries come from `PackedRBCONEntry.Create(in RBScanParameters, …)`, and `RBScanParameters` is an internal struct filled from parsed `songs.dta` data, so building them by reflection would mean porting much of YARG.Core's CON scan. Loose folders (`UnpackedIniEntry.ProcessNewEntry`) need YARG.Core's internal `FileCollection`, so the same goes for them.

**Use YARG.Core's scanner on just the plugin's folder instead.** `CacheHandler.RunScan(tryQuickScan, cachePath, badSongsPath, fullDirectoryPlaylists, baseDirectories)` is public, scans only the folders it's given, and handles every format YARG reads (CON, loose folders, `.sng`) with no reflection. With the plugin's own cache and bad-songs paths it never touches `songcache.bin`. **Tested** outside the game with nightly b4507's `YARG.Core.Package.dll`: a full scan of a test folder took 125 ms, a quick reload from the plugin's cache 73 ms, and a broken chart showed up in the plugin's bad-songs file. Not yet tried with a real CON file. The plan, persistence across restarts and the CON findings are in **`docs/LIBRARY.md`**. Caveats:

- `CacheHandler` keeps static state (`_progress`, `GlobalAudioHandler.LogMixerStatus`). Never run it while YARG's own `RunRefresh` is running.
- A scan costs time proportional to the folders scanned, not to the whole library.

Fallback when injection fails: `SongContainer.RunRefresh(false, new LoadingContext())`, a full rescan behind the loading screen.

### Hiding and removing songs (1.6.0)

The same `SortEntries` prefix leaves hidden songs (by hash) and entries for songs moved away (removed, or the download folder moved, while their files are gone) out of `cache.Entries`, keeping them to put back before the next sort, so a re-sort shows any change. The kept entries are dropped when the cache passed in is a new object (a rescan). The Library screen reads YARG's songs (hook feature **`LibraryScreen`**): `SongContainer.Songs`, `SongEntry` `Hash` (its `ToString()` is the hex hash), `Name`, `Artist`, `Album`, `Charter`, `Genre`, `Source`, `Playlist` (`SortString.Original`), `YearAsNumber`, `SongLengthMilliseconds`, `SubType` (`EntryType`: Ini, Sng, ExCON, CON), `ActualLocation` (the chart folder, the .sng, or the CON file), and `RBCONEntry.SubName` (public; not in v0.15.0, but the page is nightly only). `SettingsManager.Settings.SongFolders` (a public `List<string>` field) and `SaveSettings` take an emptied old download folder out of YARG's song folders. Without the feature the screen lists only downloads.

### Quickplay's More Options and search results (1.7.0)

Hook feature **`Quickplay`**. `MusicLibraryPopupMenu.CreateMainMenu` (private) gathers YARG's entries in `_pendingMainMenuItems`, sorts them by `POPUP_ITEM_ORDER` and lays them out (`FlushMainMenuItems`) as its last step; a postfix then adds the plugin's entries with `PopupMenu.CreateItemUnlocalized(string, UnityAction, bool)` straight to the bottom, and their action calls `PopupMenu.Close()` first, as YARG's own do. `_musicLibrary.MenuState == MenuState.Library` keeps them out of playlists and Play a Show. `MusicLibraryMenu.CreateViewList()` (protected override) returns the rows; a postfix inserts the Search Stores row at 0 while `_searchField` (`SongSearchingField`: `IsSearching`, `FullSearchQuery`) has a search, then calls `CalculateCategoryHeaderIndices(List<ViewType>)`, which `CreateNormalViewList` ran on the list before the row went in (the plugin checks that signature at startup and leaves the row out if it differs). YARG's code checks the selected row's type everywhere (`is SongViewType`), and Green on a non-song row calls its `PrimaryButtonClick`. Signatures checked in nightly b4513 with MetadataLoadContext.

### Playing a song from the Library screen (1.6.0)

Hook feature **`PlaySong`**: `GlobalVariables.State` (a static `PersistentState` struct field, so it's changed in place), its `IsPractice`, `CurrentReplay` and `PlayingWithReplay` fields and `SetPlaybackSong(SongEntry, CareerContext = null)`, then `MenuManager.Instance.PushMenu(MenuManager.Menu.DifficultySelect)`: what the music library's song row does on Green, without its library-only index reset. The `SongEntry` is found in `SongContainer.Songs` by place, sub name and hash. All found in nightly b4513.

### Duplicates and "In library"

`SongEntry.Hash` (`HashWrapper`) is YARG's chart hash, not a source's file hashes (Rhythmverse's `gamefile_hash`/`gameplay_file_hash`), which are hashes of the downloaded file. "In library" should check the plugin's own record first (`song-browser.json` with `file_id` and `gamefile_hash`), then `SongsByHash` for songs it has scanned. Matching a Rhythmverse song against songs the player got elsewhere needs artist/title matching. YARGLE's `duplicates.rs` is the reference.

## Paths

| | Value | Where |
|---|---|---|
| `Application.persistentDataPath` | Linux `~/.config/unity3d/YARC/YARG`, Windows `%USERPROFILE%\AppData\LocalLow\YARC\YARG` | Unity |
| `PathHelper.PersistentDataPath` | the above plus `/release`, `/nightly` or `/dev` by build; the `-persistent-data-path` launch argument overrides it | `Assets/Script/Helpers/PathHelper.cs` |
| `PathHelper.SongCachePath`, `BadSongsPath` | `songcache.bin`, `badsongs.txt` in `PersistentDataPath` | same |
| `PathHelper.SetlistPath` | `<launcher download location>/Setlists` (official setlists, from the `-download-location` argument), always scanned | same |
| YargNetplay received songs | `Application.persistentDataPath/NetplaySongs` (shared by stable and nightly) | `ReceivedSongs.Initialize` |

Default download folder: `~/YARG Songs/Downloads` (set from the Song Browser page), added to YARG's song folders by the plugin after the first download so downloads are permanent library songs. Details in `docs/LIBRARY.md`.

## Toasts and dialogs

- **`YARG.Menu.Persistent.ToastManager`**: static `ToastMessage`, `ToastInformation`, `ToastSuccess`, `ToastWarning`, `ToastError(string text, Action onClick = null)`. They work from any scene; wrap them in try/catch for the window before the toast manager exists (YargNetplay `src/UI/Notify.cs`).
- **`YARG.Menu.Persistent.DialogManager.Instance`**: `ShowMessage(title, text)` returns a `Dialog` (`ClearButtons`, `AddDialogButton(localizationKey, color, action)`), `ShowRenameDialog`, `IsDialogShowing`, `ClearDialog()`, `WaitUntilCurrentClosed()`.

## Fail-soft wiring

`HookTargets.All` groups targets by feature. At startup the plugin checks them (`HookChecker`); a feature with any missing target stays off, and the log names what is missing.

| Feature | Phase | Targets | If missing |
|---|---|---|---|
| `Startup` | 0 | `GlobalVariables.CurrentVersion`, `CurrentScene`, `LoadingScreen.IsActive`, `SongContainer.Count`, `PathHelper.PersistentDataPath`, `SettingsManager.Settings` | Plugin logs the error and goes idle |
| `Library` | 3 | `SongSorting.SortEntries`, `SongCache.Entries`, `CacheHandler.RunScan`, `SngEntry.ProcessNewEntry`, `SongContainer.SongsByHash/RequestContainerRefresh/RunRefresh`, `MusicLibraryMenu.OnEnable/SetReload/RefreshAndReselect`, `SettingsManager.SaveSettings` | Downloads still install; the player is told to rescan |
| `BrowsePage` | 4 | `MenuManager._menus/_openMenus/PushMenu/PopMenu`, `MenuManager.Menu.ProfileList`, `MenuObject.<Menu>k__BackingField`, `MainMenu.Start/QuickPlay`, Profiles prefab fields, `ProfileView`, navigation private fields, `Navigator.PushScheme/PopScheme`, `NavigationScheme.Entry`, `ColoredButton.OnClick/Text/SetBackgroundAndTextColor`, `MenuData.Colors`, `DialogManager.ShowRenameDialog`, `LocalizeText` | No menu entry; plugin logs why |
| `DownloadFolder` | 4 | `FileExplorerHelper.OpenChooseFolder/OpenFolder`, `PathHelper.SetlistPath`, `SettingsManager.SaveSettings` | The folder can't be changed in game; edit `[Downloads] Folder` in the config |
| `Toasts` | 2+ | `ToastManager.ToastInformation/Success/Warning/Error` | Messages go to the log only |

Harmony patches planned so far, each with its reason:

| Patch | Why no public alternative | From |
|---|---|---|
| Postfix `MainMenu.Start` | The only hook that runs on every menu-scene load with the main menu built | YargNetplay `MainMenuButton` |
| Prefix `SongSorting.SortEntries` | The only point where entries can join the library without a rescan or writing `songcache.bin` | YargNetplay `ReceivedLibrary` |
| Prefix `MusicLibraryMenu.OnEnable` | Defers the re-sort until the library is opened, so it doesn't freeze other screens | YargNetplay `ReceivedLibrary` |

## Open questions from the handoff, status

- **Can YargNetplay's in-memory add take a CON?** No, `.sng` only. A single-folder `CacheHandler.RunScan` handles CONs and everything else (tested outside the game; see `docs/LIBRARY.md`).
- **Does YARG have an on-screen keyboard?** No. It becomes a separate plugin that works on every YARG text field, including ours: `docs/TEXT-INPUT.md`.
- **Will encrypted CONs play?** No. YARG accepts only unencrypted moggs (`0x0A`, or YARG's `0xF0`) and leaves other songs out of the library. The plugin flags them after download. Nautilus isn't needed and doesn't run headless on Linux (`docs/LIBRARY.md`).
- **Which `sort_by` values work?** Only `update_date` and `downloads`; `title` and `artist` are ignored (`docs/RHYTHMVERSE.md`).
- Still open: whether `rv` zips need anything YARG can't read, and the developer token.
- New: what `Localize.Key` returns for an unknown key, for help-bar labels (Phase 4).
- New: prefab child paths on Crono141's exact build, from a hierarchy dump (Phase 4). Set `[Debug] DumpMenus = true` in the plugin's config; the dump goes to `BepInEx/song-browser-menu-dump.txt` when the main menu loads.

## The Song Browser page (built, nightly only)

Crono141's direction (2026-12-19): the browser looks and works like YARG's music library. Built from the music library page of nightly b4509, read from the in-game menu dump (`[Debug] DumpMenus`).

- **Main-menu entry:** a clone of Quickplay, inserted after it (after YargNetplay's "Online" entry when that plugin is installed). Postfix on `MainMenu.Start`, applied by hand after checking the method exists (`src/UI/MenuEntry.cs`).
- **Page:** a clone of the music library page (`MenuManager.Menu.MusicLibrary`), registered as menu id `4361` (YargNetplay uses `4242`) (`src/UI/Library/SongBrowserMenu.cs`). On the inactive clone, every reference the plugin needs is read from YARG's own components' serialized fields, so nothing depends on child paths: `MusicLibraryMenu` (`_sortInfoHeader*`, `_subHeader`, `_searchField`, `_sidebar`, `_popupMenu`, and the `ListMenu` fields `_viewObjectPrefab`, `_viewObjectParent`, `_scrollbar`), `Sidebar` (texts, album covers, source and charter backgrounds, rating image and icons, play button, ring prefab and containers), `SongSearchingField` (`_focusBorder`, `_focusBackground`). Then `MusicLibraryMenu`, `Sidebar`, `SongSearchingField`, `MusicLibraryPopupMenu` and the `FiltersMenu` child are destroyed, every `LocalizeText` removed, and every button's editor-wired click cleared (except inside the play button).
- **List height:** the library sizes its `_helpBarSpacer` to the help bar plus the join strip (`HelpBar.Instance` height + `OvershellStrip.JOIN_STRIP_HEIGHT`) each time it opens, so its last row stays above them; the browser does the same.
- **Stale rows (0.6.2):** the row container can already hold the music library's own pooled rows when the page is copied (YARG builds them when its library first opens). `ListMenu` centers the selection from the heights of everything in that container, so leftovers showed the player's own songs and pushed the cursor off screen (Crono141's video, 2026-12-20). They're destroyed before the plugin's pool is built.
- **The list:** `SongBrowserMenu : ListMenu<ViewType, SongView>` takes `MusicLibraryMenu`'s place; the three `ListMenu` fields are set by reflection before the page is first activated (its `Awake` builds the row pool). Rows are plugin `ViewType` subclasses drawn by YARG's `SongView`: `SongRowType` (title, artist plus download state, source icon), `SectionRowType` (category background, not selectable), `MoreRowType` (button background: more, loading, error, end). YARG's `SortHeaderViewType`/`SecondaryHeaderViewType` aren't used: they show star counts, which mean nothing for songs not yet downloaded. `SongView` treats non-`SongViewType` rows as non-songs, so no score, stars or favorite heart, and no marquee on long titles.
- **Sidebar** (`src/UI/Library/SidebarView.cs`): filled from the song source's data. Rings are YARG's `DifficultyRing` prefab (10, in the library's layout) with `SetInfo(icon, Instrument, PartValues)`, the source's tier as the intensity and all four difficulties marked; their raycasts are off, because a ring click edits YARG's own library search. Rating codes `ff`/`sr`/`m` map to the rating icons 1/2/3, anything else to 0. Source text and icons come from `SongSources.SourceToGameName/SourceToIcon` with Rhythmverse's `source` (mostly empty: "Custom/Unknown"). The play button is a `HelpBarButton` given a Green entry and relabelled (Download Song, Downloading 45%, In Library, Retry Download, Open Download Link). Album art is fetched for the selected song after it stays selected 300 ms, cached 30 days, decoded with `Texture2D.LoadImage` (upright, so `uvRect` isn't flipped like YARG's own covers).
- **Popups** (`src/UI/Library/BrowserPopup.cs`): a plugin subclass of YARG's abstract `PopupMenu`, added to the cloned popup object with `PopupMenu`'s serialized fields copied from `MusicLibraryPopupMenu`. Items via `CreateItemUnlocalized`.
- **Controller** (as the library): Up/Down move (wrap on a fresh press), Left/Right skip a section, Green downloads (also the sidebar button), Red clears an active search, else goes back, Yellow adds or removes keys from the parts, Blue Sort By (hold: Parts, a multi-select applied by Apply or Back), Orange More Options (parts, hide CONs, download folder, open folder, add to song folders, song page, cancel download), the search key focuses the search box. Selecting within 8 rows of the end loads the next page.
- **Folder picker and the keyboard plugin:** the picker holds a Navigator input blocker while open, which drops all menu input, so the on-screen keyboard can't be driven there (Crono141 got stuck once). The browser opens the picker a frame after its popup closes; the keyboard plugin (0.7.1) stays off the picker's fields and never opens while input is blocked.
- **Nightly only.** The page code calls nightly signatures directly (`NavigationScheme.Entry` with hold handlers, `Navigator.PushScheme` returning `UniTaskVoid`), so `tools/RefCheck` reports those against v0.15.0; on stable the page fails to build and the log says so, and the rest of the plugin runs.
- **Folder picker:** `FileExplorerHelper.OpenChooseFolder(startDir, callback)` opens YARG's own in-game file browser, blocks menu input while it's up, and calls back on the main thread. `FileExplorerHelper.OpenFolder(path)` opens the system file manager.
- **Help-bar labels:** `Localize.Key` returns the key itself for an unknown key and logs a warning, so the page uses YARG's own keys: `Menu.Common.*`, `Menu.MusicLibrary.SkipSection/SortAndFilter/MoreOptions/Search`, `Enum.SortAttribute.Keys`.
- **Previews:** `GlobalAudioHandler.LoadCustomFile(name, Stream, speed, volume)` and `StemMixer` (`Length`, `SetPosition`, `FadeIn`, `FadeOut`, `Play`, `Pause`, `Dispose`), as `YARG.Core.Audio.PreviewContext` uses them; `SettingsManager.Settings.PreviewVolume`. Feature `Previews` in `HookTargets`. See docs/PREVIEWS.md.
- **HTTPS from the game:** `HttpClient` works in YARG's Mono; YARG uses it itself (`DiscordController`, album art from api.enchor.us).
