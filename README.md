# YARG Song Browser

A BepInEx 5 plugin for [YARG](https://github.com/YARC-Official/YARG) that will add a **Song Browser** screen to YARG's own menus: search, filter and sort song sites' YARG-compatible songs (first [Rhythmverse](https://rhythmverse.co); Chorus Encore and others later), download them into a songs folder, and play them without leaving the game, with a guitar, drums or a keyboard.

**Status: the Song Browser looks like YARG's music library, 2026-12-19 (nightly only).** The main menu's **Song Browser** entry opens a copy of the music library page listing songs from Rhythmverse: sorted the way the library sorts (Song, Artist, Charter, Duration, Year, Date Added, plus Most Downloaded) with section headers, Full Band by default (Yellow adds keys), and the library's sidebar filled before download (album art, source, charter, album, genre, year, length, rating, difficulty rings) with a **Download Song** button. Settings are under Orange (More Options). Resting on a song plays a 30-second preview from Deezer (docs/PREVIEWS.md). Downloaded songs go straight into the music library, no rescan needed; one YARG can't play (such as a CON with encrypted audio) says why. The song source and downloads also work from a terminal:

```bash
dotnet run --project tools/SongQuery -- search "Iron Maiden" --instrument drums
```

```bash
dotnet run --project tools/SongQuery -- download "Iron Maiden" --instrument drums --pick 3
```

`download` installs the picked row into `~/YARG Songs/Downloads` (or `--to folder`). API notes: [docs/RHYTHMVERSE.md](docs/RHYTHMVERSE.md); downloads and the library: [docs/LIBRARY.md](docs/LIBRARY.md).

## Install

See [docs/INSTALL.md](docs/INSTALL.md) (Linux and Windows). In short: install BepInEx 5.4.23.6 into the YARG folder, put `YargSongBrowser.dll` in `BepInEx/plugins/YargSongBrowser/`, and on Linux start YARG through `run_bepinex.sh`.

The YARC Launcher removes BepInEx and the plugin whenever it updates YARG, so they have to be installed again after each update.

## Tested YARG versions

Nightly is the main target; stable is kept working from the same DLL while that stays cheap.

| YARG | Builds | Hook audit | In game |
|---|---|---|---|
| b4509 (nightly) | (b4507 DLL) | 39/39 in game | Phase 0 passed |
| b4507 (nightly) | yes | 50/50 | not yet |
| v0.15.0 (stable) | yes, and RefCheck passes on the nightly-built DLL | 50/50 | not yet |

## Build

```bash
cp local.props.example local.props   # then set YargManagedDir to <YARG folder>/YARG_Data/Managed
```

```bash
dotnet build src -c Release
```

Check a YARG install for every internal the plugin uses, without running it:

```bash
dotnet run --project tools/HookAudit -- "<YARG folder>/YARG_Data/Managed"
```

Check that a DLL built against one YARG also binds to another (every YARG and Unity member it calls exists there with the same signature):

```bash
dotnet run --project tools/RefCheck -- src/bin/Release/netstandard2.1/YargSongBrowser.dll "<other YARG folder>/YARG_Data/Managed"
```

## Layout

- `src/Plugin.cs`: BepInEx entry point, config and startup checks.
- `src/UI/Library/`: the Song Browser page, a clone of YARG's music library page driven by the plugin (list, sidebar, popups); `src/UI/MenuEntry.cs`: its main-menu entry. `src/Browse/`: the result list (paging, ranking, hiding CONs) and row text, without Unity, tested in `tests/`.
- `src/Game/BrowserServices.cs`: the source, results and download queue, kept for the whole session.
- `src/Game/`: everything that touches YARG. `HookTargets.cs` lists every YARG internal used; `HookChecker.cs` checks them; `YargProbe.cs` reads YARG's public state.
- `src/Sources/`: song sources behind one interface (`ISongSource`: search and download), the shared models and the disk cache. `src/Sources/Rhythmverse/`: the Rhythmverse source (its website API client, parser, dictionary and downloader). `src/Downloads/`: the download queue, installer, installed-songs index and the CON external-processing hook (`IConConverter`, loaded from the colocated `RbCon2Yarg.dll` - docs/LIBRARY.md), the same for every source. None of these reference Unity or YARG; all are tested in `tests/`.
- `tools/HookAudit/`: the offline hook check. `tools/RefCheck/`: checks a built DLL binds to another YARG install. `tools/SongQuery/`: searches and downloads from a terminal, through the plugin's own code.
- `docs/HOOKS.md`: YARG's hook points and how they differ between versions. `docs/INSTALL.md`: installing.
- `docs/TEXT-INPUT.md`: how the browser works with the on-screen keyboard plugin ([Crono141/yarg-onscreen-keyboard](https://github.com/Crono141/yarg-onscreen-keyboard)). `docs/PLUGIN-MANAGER.md`: a planned tool that reinstalls BepInEx and plugins after YARG updates. `docs/LIBRARY.md`: where downloads go, single-folder scans, CON files. `docs/PREVIEWS.md`: song previews from Deezer.
- `reference/`: prior-art repos cloned for reading (git-ignored).

## Built on the work of

- [YARG](https://github.com/YARC-Official/YARG) by YARC (LGPL-3.0): the game this extends. The plugin doesn't change or redistribute it.
- [BepInEx](https://github.com/BepInEx/BepInEx) and [HarmonyX](https://github.com/BepInEx/HarmonyX): the mod loader and patching library.
- [YargNetplay](https://github.com/Johnnycyan/YargNetplay) by Johnnycyan (MIT): the template for the in-game half: pages cloned from YARG's own menus, the main-menu entry, adding songs to the library without a rescan, toasts, installers.
- [YARG-Setlist-Bridge](https://github.com/d4g/YARG-Setlist-Bridge) (Unlicense): building against an installed YARG, and switching features off when YARG's internals change.
- [YARGLE](https://github.com/djrobson5/YARGLE) by djrobson5 (MIT): the Rhythmverse source's response parsing is adapted from it; also the reference for downloads, duplicates and CON reading.
- [LemmeGetThatSong](https://github.com/shawkin6cbu/LemmeGetThatSong) (MIT): container detection by magic bytes, CON unpacking, Rhythmverse and Encore search.
- [YASS](https://github.com/DevPrice/YASS) by DevPrice (Unlicense): reading `songcache.bin` and YARG's data paths.
- [Bridge](https://github.com/Geomitron/Bridge) by Geomitron (GPL-3.0): reference only, for the Chorus Encore API.
- [yarg-browser](https://github.com/pboutin/yarg-browser) by pboutin (no license): reference only, for request shapes.
- [Rhythmverse](https://rhythmverse.co) and its chart authors, whose work this browses. The browser will show each song's charter and link to its Rhythmverse page.

[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) lists which files started from another project's code.

## License

MIT, see [LICENSE](LICENSE).
