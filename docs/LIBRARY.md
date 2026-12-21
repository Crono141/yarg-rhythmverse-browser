# Downloads in YARG's library (design)

How downloaded songs become permanent parts of YARG's library, show up within seconds of downloading, and survive restarts. Built in Phases 2 and 3. The YARG internals named here are described in `docs/HOOKS.md`.

## Where downloads go

- **Setting:** `[Downloads] Folder` in the plugin's BepInEx config, set on the Song Browser page: type a path into the field (the on-screen keyboard plugin works there), or **Change Folder** for YARG's own folder picker. The page creates the folder, checks it can be written, saves the setting and, unless YARG already scans it (it is one of YARG's song folders or inside one), adds it to YARG's song folders. It refuses YARG's install folder, YARG's data folder and the launcher's setlist folder. Songs already downloaded stay in the old folder. **Add to Song Folders** appears while the current folder isn't scanned.
- **Added by itself (1.2.2, Crono141, 2026-12-20):** once the download folder exists (after the first download), the plugin adds it to YARG's song folders without being asked: at startup once the library has loaded, and after each download (`DownloadFolder.AddAutomatically`). It does this once per folder and remembers it in `[Downloads] AddedToSongFolders`, so a player who removes it from YARG's song folders isn't overruled; More Options' entry adds it back. A folder that doesn't exist yet isn't added, so YARG never scans a missing folder.
- **Default:** `~/YARG Songs/Downloads` (`Documents\YARG Songs\Downloads` on Windows), set on the Song Browser page. Earlier plan: `<YARG's first song folder>/Rhythmverse`. Because it's inside a folder YARG already scans, the songs are part of YARG's library for good, even if the plugin is removed.
- **If YARG has no song folders yet**, or the player picks a folder outside all of them: use or create the folder and add it to YARG's own song folders (`SettingsManager.Settings.SongFolders`, then `SettingsManager.SaveSettings()`), after telling the player. **This is Crono141's own setup:** the Phase 0 log on nightly b4509 showed `Song folders: none set in YARG` with 113 songs, which all come from the launcher's setlist folder (`PathHelper.SetlistPath`, scanned on top of the song folders and not listed among them). **Decide (Phase 2):** where to create the folder then. Recommended: `~/YARG Songs/Downloads` on Linux and `Documents\YARG Songs\Downloads` on Windows, visible in the file manager and outside YARG's install and data folders, so launcher updates never touch it.
- **Layout:** one entry per download. A chart archive (zip or 7z) unpacks to `<Folder>/<Artist> - <Title> [<charter>]/`. A CON is stored as-is in that folder as a single file. Each gets a `song-browser.json` with `file_id`, `gamefile_hash`, `file_updated` and the download date.

## Phase 2: downloading and installing (built 2026-12-19)

`src/Downloads/` (no Unity or YARG references, 26 tests):

- `DownloadQueue`: two downloads at a time; each item goes Queued → Downloading (with progress) → Installing → Installed, or ends AlreadyInstalled, External (Google Drive etc.), Failed (with the reason) or Cancelled. Network errors are retried twice, from the start (the server can't resume). Failed and cancelled items can be retried. Any unexpected error still ends the item as Failed.
- Each source downloads its own files (`ISongSource.DownloadAsync`). Rhythmverse's (`RhythmverseDownloader`): the API's `download_url`, falling back to the download page (`docs/RHYTHMVERSE.md`); gives up on a connection silent for 60 s.
- `Installer`: detects the file by its first bytes; stores CONs and `.sng` as they are; unpacks zip, 7z and rar (SharpCompress), lifting a single wrapper folder, skipping `__MACOSX`/`.DS_Store`/`Thumbs.db`, refusing entries that would land outside the folder. Builds in a staging folder and moves it into place, so a failed install leaves nothing. Re-installing replaces the old copy; a different file with the same name gets its file id added.
- `InstalledIndex`: reads every `song-browser.json` for "In library" and to skip files already installed (by source and file id, or by the source's file hash when re-listed). The record names the source it came from.
- **Downloads in progress go outside the songs folder** (the system temp folder by default). Leftovers from a crash are removed when the queue starts. Found the hard way: a leftover download inside the songs folder showed up in YARG's scan as a second copy of the song.

**Checked with real files:** "Hell On Earth" (a Clone Hero zip) and "Blood Brothers" (a CON by NoobSalad) downloaded and installed with `tools/SongQuery download`, and nightly b4507's own scanner accepted both (`UnpackedIniEntry`, `PackedRBCONEntry`). The encrypted "Sweet Child o' Mine" CON was rejected with "Mogg file uses unsupported encryption", as the bad-songs plan expects.

**7z under Mono:** SharpCompress's 7z decoder fails on Ubuntu's Mono 6.8 (`MissingMethodException` on `ReadOnlySpan<T>.get_Item`), because that Mono's `mscorlib` lacks the `ref readonly` modifier that .NET Standard 2.1 code expects. YARG's own `mscorlib` has it (checked in its metadata), and Unity supports .NET Standard 2.1 libraries, so it should work in game; zip and CON installs and Newtonsoft passed under Mono. To confirm with a real 7z in YARG once downloads are wired in (Phase 3 or 4). If it ever fails there, that download fails with the error; nothing else breaks.

**Shipped DLLs:** the plugin folder holds `YargSongBrowser.dll`, `SharpCompress.dll`, `Microsoft.Bcl.AsyncInterfaces.dll` and `System.Text.Encoding.CodePages.dll`. YARG already has System.Memory, System.Buffers, System.Numerics.Vectors and System.Runtime.CompilerServices.Unsafe, so those aren't shipped (a second copy could clash). An optional `RbCon2Yarg.dll` (the CON external-processing hook, "CON external processing" below) is a manual copy, not part of the build.

## Being in a library folder isn't enough on its own

YARG's startup scan is a **quick scan**: it only reads `songcache.bin` and never looks at the folders (`LoadingScreen` calls `SongContainer.RunRefresh(quick: true)`; no setting changes that). It **falls back to a full scan** only when the cache can't be used (`CacheHandler.LoadCacheToMemory` and `QuickScan` in YARG.Core):

- `songcache.bin` is missing or too small;
- its format version doesn't match the running YARG (`CACHE_VERSION`, a date such as `26_12_05_01`). YARG updates bump it now and then, and nightlies often, so **the first start after some updates is a full scan**;
- the "full directory playlists" setting was flipped since the cache was written;
- the cache gives zero songs.

Otherwise `songcache.bin` is only rewritten by a full rescan (the Refresh button in the music library or settings). So between those events, a song downloaded today would vanish after a restart until the next full rescan, wherever it is stored. A quick way to see which kind of scan ran: YARG logs `Scan time: <n>s` after each one; a quick scan takes a fraction of a full scan's time.

The plugin covers that gap itself, with YARG's own scanner pointed at **just the download folder**.

## Scanning a single folder

`YARG.Core.Song.Cache.CacheHandler.RunScan(tryQuickScan, cachePath, badSongsPath, fullDirectoryPlaylists, baseDirectories)` is public, and it scans only the folders it's given. With the plugin's own cache and bad-songs paths it **never touches `songcache.bin`**.

Tested outside the game with nightly b4507's `YARG.Core.Package.dll`, on a folder holding one chart song, one broken chart and one fake CON:

| Run | Result |
|---|---|
| Full scan of the folder | 1 song (`UnpackedIniEntry`, artist, title, charter and hash read), **125 ms** |
| Quick scan from the plugin's own cache | the same song, **73 ms** |
| Broken chart | listed in the plugin's bad-songs file: `notes.chart — No notes found` |
| File with only a `CON ` header and no file table | skipped silently, not reported |

The plan:

1. **After each download:** scan only that song's new folder, on the thread pool. If it yields a song, add it to the library right away (step 3). If it lands in the bad-songs file instead, mark the song "Can't play" with YARG's reason. If it yields nothing at all, the file isn't a song YARG recognizes.
2. **At startup**, after YARG's own scan: run a full scan of the whole download folder with the plugin's cache. That re-reads the cache and only parses folders that are new or changed. It picks up everything downloaded since YARG's `songcache.bin` was last written.
3. **Adding to the library:** a Harmony prefix on `SongSorting.SortEntries` adds the plugin's songs to YARG's in-memory cache whenever YARG sorts (YargNetplay's `ReceivedLibrary` pattern), skipping any hash YARG already has. Then `SongContainer.RequestContainerRefresh()` and `MusicLibraryMenu.SetReload(Full)`.
4. **Once the player runs a full rescan**, YARG's own cache includes the downloads and step 3 skips them all. The plugin's part fades out by itself, and there are never duplicates.

Rules:

- Never run the plugin's scan while YARG's `RunRefresh` is running. `CacheHandler` keeps static progress state that YARG's loading screen reads.
- Fallback when anything in step 3 is missing in a YARG version (the hook check turns `Library` off): tell the player to press Refresh, which does a full rescan.

## Built: downloads play without a rescan (0.7.0, Crono141, 2026-12-20)

`src/Game/DownloadLibrary.cs`, following the plan above with one correction: `RunScan` writes its cache for exactly the folders it's given, so scanning only the new song's folder would drop every other download from the plugin's cache. The plugin scans the **whole download folder** each time (a full scan that reuses its cache, so folders it has seen cost little).

- **When:** once after YARG's startup scan (the loading screen has gone), after each download, and after the download folder changes. Never while YARG's loading screen is up, one at a time (a request during a scan makes it run once more, and waits for that).
- **Files:** `BepInEx/cache/YargSongBrowser/downloads-songcache.bin` and `downloads-badsongs.txt`. YARG's `songcache.bin` and `badsongs.txt` are never touched.
- **Into the library:** a Harmony prefix on `SongSorting.SortEntries` (internal) removes what it added last time and adds each scanned song whose hash YARG lacks. `Refresh` skips the re-sort when nothing is missing, re-sorts at once only while the music library is open (`RefreshAndReselect`), and otherwise on `MusicLibraryMenu.OnEnable` (a prefix), because the sort takes seconds on a big library. After the player's next full rescan YARG has the songs itself and the plugin adds none.
- **Messages:** the download toast waits for the scan: "It's in your music library", "YARG can't play it: its audio is encrypted" (YARG's own reason, from the bad-songs file), or "YARG didn't find a song in it". A rejected download shows "Can't Play" on its row and its green button.
- **Bad-songs format** (`src/Downloads/BadSongsFile.cs`): "Total Errors: N", then per song its path, reason lines and a blank line. A song inside a CON is listed as `<CON path> - <song id>`, so it's matched to its download by folder.
- **No duplicates when the download folder is also a YARG song folder** (the usual setup): YARG's scan and the plugin's use the same scanner on the same files, so a song YARG has is found by its hash and not added. **Updated songs** (re-downloaded because the chart changed) get a new hash while YARG's cache still holds the old one at the same folder; the plugin removes that stale entry and adds the fresh one (0.7.1), matching by location with every fresh hash there, since all songs of a CON pack share the CON's path. This only applies when the paths are spelled the same in YARG's song folders and the plugin's setting.
- **Limits:** `SongContainer.RequestContainerRefresh` does nothing while YARG's library is empty, so a player with no songs at all still needs one rescan.

## CON files

Researched in YARG.Core (stable v0.15.0 and nightly behave the same), Nautilus, LemmeGetThatSong and YARGLE.

**What YARG reads natively:**

- CON, LIVE and PIRS packages, detected by their first bytes, whatever the file extension.
- Multi-song packs: each song in `songs/songs.dta` becomes its own entry, and one bad song doesn't reject the pack.
- Pro upgrades, inside the CON or as a `songs_upgrades` folder.
- Extracted "ex-CON" folders: a `songs/` folder holding `songs.dta`, with `songs/<name>/<name>.mid` and `.mogg`.

**Encrypted audio is the one real limit.** YARG reads the first 4 bytes of each song's `.mogg` and accepts only version `0x0A` (unencrypted) or `0xF0` (YARG's own format). Anything else is rejected at scan time with "Mogg file uses unsupported encryption" (`ValidateMoggHeader` in `SongEntry.RBCON.cs`). The song is left out of the library, not listed as unplayable. YARG never decrypts.

**What the plugin should do:**

1. **Store CONs as-is.** Extracting to ex-CON gains nothing, because the same mogg check applies to extracted folders. (With the external-processing hook below in place, a CON is converted to the extracted layout with its audio processed instead — see "CON external processing".)
2. **Flag encrypted songs right after download**, from the single-folder scan's bad-songs output (no extra parser needed). Show "Can't play: encrypted audio" on the song, per song for packs, and offer to delete the file. Still worth doing: it covers CONs the hook could not process (they keep the warning path below).
3. **Later, optionally:** check before downloading by reading just the CON's file table and the mogg's first bytes with HTTP range requests. That needs an STFS reader (YARGLE `src-tauri/src/stfs/`, MIT) and hosts that allow range requests. Not verified.
4. **An external converter hook (2026-12-19)**: see "CON external processing" below.

**Nautilus isn't needed and wouldn't work here.** It's a .NET Framework WinForms app for Windows, whose decryption is in a closed DLL shipped only with its releases. It runs under Wine with known issues and has no headless mode: its command-line switches only open GUI windows. Its "Extract to YARG exCON" output is the ex-CON layout above with the moggs decrypted, so its only advantage over a plain CON is the decryption. Its own changelog says converting CONs for YARG is no longer necessary.

**Prefer formats that can't be encrypted** (Crono141, 2026-12-19). Rhythmverse's data doesn't say whether a CON's audio is encrypted (checked: `encoding` is the text encoding, `audio_type` is single/multitrack), and its server ignores range requests, so a CON can't be checked before it's downloaded. But only Rock Band CONs (`rb3xbox`) can carry encrypted audio; Clone Hero zips, 7z and `.sng` charts can't. So the browse page ranks non-CON formats first within each page (so loading the next page never moves rows already shown) and has a **Hide Rock Band CONs** switch; both are done in the plugin (`src/Browse/BrowseResults.cs`), because the API refuses a `gameformat` filter. Still to do (Phase 3): push down CONs the plugin has already found encrypted.

**First real data point (2026-12-19):** the most-downloaded file on Rhythmverse ("Sweet Child o' Mine", a CON by Farottone) has encrypted audio; YARG's scanner rejected it ("Mogg file uses unsupported encryption").

**Still to measure on real downloads:** what share of Rhythmverse's CONs have encrypted audio. Crono141's first test downloads will tell us; the 100-song sample in the handoff didn't look at audio.

## CON external processing (RbCon2Yarg.dll)

Built 2026-12-19. When an external converter library, `RbCon2Yarg.dll`, is next to the plugin, Rock Band CON downloads go through it; without it nothing changes. There's no setting or UI. **The library isn't part of this project and isn't provided.**

**How it is wired in:**

- `src/Downloads/IConConverter.cs`: the hook interface. `RbCon2YargConverter.cs` loads `RbCon2Yarg.dll` **reflectively** from the plugin's own folder (`BepInEx/plugins/YargSongBrowser/`) and calls `RbCon2Yarg.Converter.ConvertFile(string con, string destination)`, so the plugin builds and runs without it. The probe runs once per session when a download folder is opened; its outcome is logged (`External processing active: ...` / `... not next to the plugin; ...`).
- `Installer.InstallCon`: for a CON download with the hook available, the CON is converted into the staging folder. The converted tree is kept **only when at least one song was actually processed**; otherwise the CON is stored as it is, and any conversion failure also falls back to storing the CON, so the hook never fails an install. A converted song's `song-browser.json` records `"converted": true` plus any warnings (`conversion_warnings`).
- The tests run on fake converters; pass `-p:RbCon2YargDll=<path>` to run them against a real library.

## The Library screen (1.6.0, Crono141, 2026-12-21)

Crono141 wanted a library manager more than a download manager: per-song hide and delete for duplicates, and the video fixes (docs/VIDEOS.md), over YARG's **whole library**. His answers: the whole library; Remove moves a song to a Removed Songs folder, to put back or empty later; and changing the download folder offers to move the downloads.

**Lists** (`src/Manage/LibraryViews.cs`, no Unity): In Progress and Failed come from the downloads (`DownloadsList.Build`); All Songs, Duplicates and No Video from YARG's song list (`SongContainer.Songs`, copied into `LibrarySong`s by `YargProbe.LibraryEntries`); Downloaded joins the two (each library song inside a download's folder, or the download alone when YARG has no song from it); Hidden and Removed from `library.json`. Everything but the download lists is built on the thread pool whenever YARG's song list, the choices or the downloads change, each song's video looked up once (`LibraryViews.BuildAll`). Duplicates: same artist and full title (case, accents and punctuation ignored, so "(2x Bass Pedal)" stays apart).

**`library.json`** (`BepInEx/config/YargSongBrowser/`, so the installer's config snapshot keeps it across YARG updates; `LibraryChoices`): hidden songs (hash, name, place), removed songs (each file moved and where to), the video each song got and those turned down, earlier download folders, and places songs were moved away from.

**Hide** goes by YARG's chart hash. The `SortEntries` prefix (above) takes hidden songs out of `cache.Entries` after adding the downloads, and keeps what it took; the next sort puts them back first, then takes out whatever is hidden then. So unhiding needs only a re-sort (`DownloadLibrary.Resort`), and a rescan (a new `SongCache`) drops the kept entries. Hidden songs stay out after restarts, since every sort filters them.

**Remove** (`LibraryFiles.Remove`) moves the chart folder, `.sng` or CON (with the pack's own `<sub>.*` videos, into a folder named for the CON) to the Removed Songs folder: `[Library] RemovedSongsFolder`, else `Removed Songs` beside the download folder, else `~/YARG Removed Songs`; never inside one of YARG's song folders or the setlist folder, or YARG would find the songs there again. YARG's cache still lists the song at its old place until it rescans, so the same prefix takes out any entry under a removed (or moved-away) place **whose files are gone**; a song restored, or downloaded again to the same place, shows again. **Put It Back** refuses if something is at the old place now. Moves keep last-write times (a copy across drives sets them), because YARG refuses a song whose files' times changed since its scan; a restored song plays from YARG's own entry.

**Changing the download folder** (`FolderActions.Change`): if the old folder has downloads (folders with `song-browser.json`) and neither folder is inside the other, the page asks. **Move** (`LibraryFiles.MoveDownloads`, `LibraryActions.MoveDownloads`): each download is moved (skipped if the new folder has one of that name), hidden songs, video records and removed songs' places follow (`LibraryChoices.Relocate`), the old place is noted as moved away so YARG's stale entries are left out until it rescans, the new folder is scanned so the moved songs are added, and the old folder is taken out of YARG's song folders (`DownloadFolder.RemoveFromYargSongFolders`, only an entry naming exactly that folder) when nothing but hidden files is left. **Keep**: the old folder stays a YARG song folder and is remembered (`EarlierDownloadFolders`), so the Downloaded list still has its songs.

Checked with tests (`tests/LibraryManageTests.cs`: hiding, removing a chart and a CON pack and putting them back, deleting a video and restoring song.ini, moving downloads, the lists). In game: to be checked by Crono141.

