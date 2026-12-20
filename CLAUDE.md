# YARG Song Browser

BepInEx 5 plugin (`netstandard2.1`) that adds a song browser to YARG's menus: search song sites (Rhythmverse and Chorus Encore; browse one store, search both) and download into YARG's library. **Source-agnostic:** say "Rhythmverse" only for the website and its own code (`src/Sources/Rhythmverse/`), never in the plugin's names. **Nightly YARG is the main target**; keep stable building from the same DLL while that's cheap. The plan, phases and Rhythmverse API notes are in the handoff doc ("YARG Song Browser — Claude Code handoff"); `docs/HOOKS.md` has YARG's hook points, `docs/TEXT-INPUT.md` how the search box works with the separate keyboard plugin (Crono141/yarg-onscreen-keyboard), `docs/LIBRARY.md` downloads, scanning and CONs. Read them before writing UI or hook code.

## Build and check

```bash
dotnet build src -c Release                                          # needs local.props (copy local.props.example)
dotnet run --project tools/HookAudit -- "<YARG>/YARG_Data/Managed"   # every YARG internal used, offline
dotnet run --project tools/RefCheck -- <built dll> "<other YARG>/YARG_Data/Managed"  # one DLL for nightly and stable
dotnet test tests                                                    # sources, parser, cache, downloads
dotnet run --project tools/SongQuery -- search "Iron Maiden" --instrument drums
```

- The cloud environment "YARG plugins" allows rhythmverse.co and Chorus Encore (api.enchor.us, files.enchor.us). Keep live calls to a handful (robots.txt disallows crawling); prefer the saved responses in `tests/fixtures/`. API notes: `docs/RHYTHMVERSE.md`, `docs/ENCORE.md`.

- The build compiles against an installed YARG's `YARG_Data/Managed`, never YARG's source. Never commit those DLLs; every reference is `Private="false"`.
- `BepInExCoreDir` builds without `nuget.bepinex.dev` (point it at a `BepInEx/core` folder).
- There's no YARG in CI or the cloud sandbox: in-game behavior is checked by Crono141 at each phase's check.

## Ground rules (from the handoff)

- Never modify YARG's files or install folder, except BepInEx and the plugin's own folder.
- Only make requests to song sources that a player action triggers. No crawling, no pre-fetching beyond the next page. Normal browser User-Agent; one list request and two downloads at a time.
- Every network and file call is async and off Unity's main thread; touch YARG and UI only on the main thread.
- Every YARG internal used goes in `src/Game/HookTargets.cs` and `docs/HOOKS.md`. Reflection lookups and Harmony patches check their target first and fail soft: a missing target switches its feature off and is logged.
- YARG-facing code that names YARG types directly sits in `NoInlining` methods (`src/Game/YargProbe.cs` pattern).
- The Song Browser page is **nightly only** (Crono141, 2026-12-19): it's a clone of nightly's music library page and calls nightly signatures directly. The rest of the plugin should keep loading on stable; the page failing to build there is logged, not thrown. RefCheck against stable lists what the page uses that stable lacks. A clean Mono JIT run proves nothing here: Mono resolves members lazily.
- `src/Sources/`, `src/Downloads/` and `src/Browse/` stay free of Unity and YARG references so they can be tested outside the game. A new source implements `ISongSource` and goes in `src/Sources/<Name>/`.
- A file that starts from another project's code gets a header comment naming the source repo and file, and `THIRD_PARTY_NOTICES.md` is updated in the same commit.
- Commit at the end of each checklist item. Don't start a phase before Crono141 has passed the previous phase's check.
- Crono141 runs Linux (CachyOS, Bazzite): test paths and scripts on Linux first; keep Windows working.
- `installer/install.sh` and `installer/install.ps1` are shared with the keyboard plugin (Crono141/yarg-onscreen-keyboard) and must stay identical in both repos: change them here, copy them there, and raise `INSTALLER_VERSION` / `$InstallerVersion` when they change. Test them against a mock `HOME` / `LOCALAPPDATA` (pwsh is a dotnet tool) before shipping.
- `reference/` holds cloned prior-art repos (YARG, YargNetplay, YARG-Setlist-Bridge, YARGLE). It's git-ignored; read it, don't build it.
