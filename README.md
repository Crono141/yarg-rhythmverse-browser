# YARG Song Browser

A BepInEx 5 plugin for [YARG](https://github.com/YARC-Official/YARG) that adds a **Song Browser** to YARG's Quickplay music library: browse, search, preview and download songs from song sites without leaving the game, then play them straight away. It works with a guitar, drums, a gamepad, a mouse or a keyboard. Two stores: [Rhythmverse](https://rhythmverse.co) and [Chorus Encore](https://www.enchor.us).

**Status: 1.7.0 (2026-12-21), not yet released: being playtested. Needs nightly YARG** (tested on b4513).

## What it does

- **Inside Quickplay** (1.7.0). At the bottom of the music library's More Options (Orange): **Download Songs** opens the browser, **Manage Library** the Library screen. While you search the library, the first row is **Search Stores for "…"**, which searches the stores for the same words; Red from there goes straight back to Quickplay, where your search still shows (with anything you just downloaded). Manage Library opens on All Songs. Back, and YARG after a song, return to Quickplay. There's no main-menu entry any more (with YargNetplay's Online entry the main menu didn't fit the screen); a small one appears only if a YARG update breaks the Quickplay hooks.
- **Two stores.** Browsing lists one store, picked under More Options (Store: Rhythmverse or Chorus Encore). A search asks both and lists their songs together in one sorted list; each row ends with the store's icon (Rhythmverse's infinity, Encore's "CE"). Scrolling near the end loads the next page from each store. (YARG Charts, the third site in the plan, lists Rhythmverse's own songs, so searching Rhythmverse covers it: docs/ENCORE.md.)
- **A page that looks and works like YARG's music library.** Quickplay → More Options → **Download Songs** opens a copy of the music library page: the search bar, the "SORTED BY …" header, the song list with section headers, and the sidebar with album art, source, charter, album, genre, year, length, content rating and the instrument difficulty rings, all filled in before you download.
- **Sort** (Blue) by Song, Artist, Charter, Duration, Year, Date Added or Most Downloaded (and Most Thanked while searching), either way round. Browsing Chorus Encore lists its newest charts only (it has no other order); search to sort its songs. Clicking the sort header or the parts label with a mouse opens the same menus; the arrows reverse the order.
- **Filter by parts** (hold Blue): Full Band (guitar, bass, drums, vocals) by default; tick any mix of parts. Yellow toggles keys.
- **Search** by artist or title, with YARG's search bar (and the [on-screen keyboard plugin](https://github.com/Crono141/yarg-onscreen-keyboard) on a controller).
- **30-second previews**: resting on a song plays its preview from Deezer, like the music library's own previews. Can be turned off.
- **One-button downloads** (Green, "Download Song") from Rhythmverse's own files, Google Drive and Dropbox links (files and folders), and Chorus Encore's `.sng` files, with their video backgrounds (or without: More Options). Two downloads run at a time; the row shows progress, then "In Library".
- **Play without a rescan.** A downloaded song appears in the music library straight away. A newer version of a song replaces the old one in the library. A song YARG can't play says so ("Can't Play") with YARG's reason, and Green on it offers Download Again, Find Other Charts or Remove Download.
- **Knows your library.** Songs you already have are marked ("In Library", or "Other Chart in Library" for a different chart of the same song), or hidden if you choose.
- **Manages your library** (the Library screen): your downloads and every song in YARG's library, with lists of duplicates, songs without a video, hidden and removed songs. Hide a song, remove it (and put it back), find its music video, or delete a bad one and find a different one.
- **Hides what it can't download**: official DLC whose link only leads to a store, and (optionally) Rock Band CON files.
- **Settings** under Orange (More Options): the store to browse, previews, video backgrounds, hide songs in your library, hide Rock Band CONs, and the download folder (picked in game). Downloads go to `~/YARG Songs/Downloads` (Linux) or `Documents\YARG Songs\Downloads` (Windows) unless you change it.
- **Polite to the song sites**: it only asks a store for what you look at (one page at a time, the next page when you scroll near the end of its list), with one list request per store and two downloads at a time, and caches answers and album art.

Song charts are the work of their authors: each song shows its charter, and More Options opens a Rhythmverse song's page there.

## Screenshots

Browsing Rhythmverse's newest songs (Full Band + Keys), with the selected song's album art, details and difficulty rings in the sidebar:

![The Song Browser page: songs sorted by date added, each row with album, RB CON tag, thanks, downloads and the store's icon, and the sidebar with album art and a Download Song button](docs/images/browse.webp)

| More Options (Orange) | Sort By (Blue) |
|---|---|
| ![The More Options popup: open song page, browse store, parts, song previews, hide songs in my library](docs/images/more-options.webp) | ![The Sort By popup: most downloaded, date added, song, artist, charter](docs/images/sort-by.webp) |

## Install

Get the release zip (`YargSongBrowser-<version>.zip`) and unzip it. **Close YARG** before installing.

### Windows

1. Double-click **Install YARG Song Browser.bat**.
2. It finds your YARG installs from the YARC Launcher (it asks which one if there are several), installs BepInEx 5.4.23.6 there if it's missing, and copies the plugin.
3. It asks whether to **put everything back automatically after YARG updates**. Say yes (see below).
4. Start YARG from the YARC Launcher as usual, open **Quickplay**, and choose More Options → **Download Songs**.

### Linux (CachyOS, Bazzite and others)

1. Open a terminal in the unzipped folder and run:

   ```bash
   bash install.sh
   ```

   It needs `unzip`, and `curl` or `wget` (all usually installed already). It finds your YARG installs from the YARC Launcher, installs BepInEx 5.4.23.6 if it's missing, copies the plugin, and asks about the automatic reinstall (say yes). To install into a YARG folder that isn't from the launcher: `bash install.sh "/path/to/YARG folder"`.
2. **Start YARG from the new "YARG (with plugins) Nightly b####" app shortcut** in your applications menu, not the launcher's Play button (see below why).
3. Open **Quickplay** and choose More Options → **Download Songs**.

**Bazzite or SteamOS Game Mode:** in Desktop Mode, add the "YARG (with plugins)" shortcut to Steam as a non-Steam game (Steam → Games → Add a Non-Steam Game), then start it from Game Mode.

#### Why not the launcher's Play button on Linux?

On Linux, BepInEx (the mod loader) only loads when YARG is started through `run_bepinex.sh`, which BepInEx puts in the YARG folder. The YARC Launcher's Play button starts YARG directly, so YARG runs fine but **without any plugins**. The launcher has no setting to change that, and the only way to make its Play button load BepInEx would be to replace YARG's own program file, which this project won't do (it never changes YARG's files, and the launcher would undo it on the next update anyway).

So the installer adds a shortcut instead. It does three things each time:

1. If a YARG update removed BepInEx or the plugin, it puts them back (with your other plugins and settings, see below).
2. It starts YARG through `run_bepinex.sh`.
3. When you quit, it saves a copy of your plugins and their settings.

On Windows none of this is needed: BepInEx loads through a `winhttp.dll` next to `YARG.exe`, so the launcher's Play button loads it.

#### YARG.exe under Wine or Proton

`install.sh` also handles a Windows YARG (`YARG.exe`) run through Wine or Proton: it installs the Windows BepInEx. Wine must then be told to load BepInEx's `winhttp.dll`: start YARG with `WINEDLLOVERRIDES="winhttp=n,b"` (Steam or Lutris launch options: `WINEDLLOVERRIDES="winhttp=n,b" %command%`).

### Where downloaded songs go

**Nothing to set up first.** Songs download to `~/YARG Songs/Downloads` (Linux) or `Documents\YARG Songs\Downloads` (Windows); the folder is made with the first download. Each song shows up in YARG's music library straight away. The plugin also adds the folder to YARG's song folders (YARG's Settings → Songs) by itself, after the first download, so the songs stay in your library even when YARG starts without the plugin.

- **Another folder:** Orange (More Options) → **Download Folder** → pick or type a folder. It's added to YARG's song folders too. Songs already downloaded stay where they are.
- **Taking it out:** if you remove the download folder from YARG's song folders yourself, the plugin leaves it out (it adds each folder once). More Options → **Add Download Folder to YARG's Song Folders** puts it back.
- **Open Download Folder** (More Options) shows it in your file manager.

### Music videos for downloads

Downloaded songs can get their music video, synced to the chart, from [chvideo](https://github.com/shrunbr/chvideo), a free tool. After each download that comes without a video, the plugin asks chvideo to find the official video on YouTube, check by its audio that it's the same recording, and add it to the song. It runs in the background, one song at a time; a message says when a video was added, or why not.

#### Setting up the video tools (asked once)

chvideo isn't in the plugin's zip, which stays small. The first time a video is wanted and no chvideo is found (a download finishes, or you press Find Video), the plugin **asks before downloading anything**: "Set up music videos? This downloads chvideo, Python and FFmpeg once (450 to 650 MB)". **Set Up** does it in the background, in a few minutes; **Not Now** doesn't ask again after downloads (More Options → **Set Up Music Videos** is there whenever you want it).

What Set Up downloads, all into one folder of its own: `~/.local/share/YargPlugins/tools/video` on Linux, `%LOCALAPPDATA%\YargPlugins\tools\video` on Windows. YARG updates don't touch it, and deleting it removes everything.

| What | From | Why |
|---|---|---|
| [uv](https://github.com/astral-sh/uv) (MIT/Apache-2.0) | uv's GitHub releases | Installs Python and chvideo, in that folder only |
| Python 3.13 (PSF license) | uv's Python builds | Runs chvideo. Your system's Python isn't used or changed |
| chvideo (MIT) with numpy, scipy, [yt-dlp](https://github.com/yt-dlp/yt-dlp) (Unlicense) and deno (MIT) | Crono141's chvideo on GitHub (it has `--skip-video`, which Find Different Video needs); the rest from PyPI | Finds, checks, syncs and saves the videos |
| [FFmpeg](https://ffmpeg.org) (LGPL), only if your system has none that makes VP8 videos | [BtbN's FFmpeg builds](https://github.com/BtbN/FFmpeg-Builds) on GitHub | chvideo encodes the VP8 videos YARG plays |

It takes about 450 MB with your system's FFmpeg (CachyOS and Bazzite have one), and up to about 650 MB with its own. Only 64-bit Linux and Windows are supported.

**Updates:** YouTube changes its site now and then, which breaks yt-dlp until a new version is out. With **Auto-Update Tools** on (More Options, or `[Videos] UpdateToolsAutomatically`, on by default), the plugin reinstalls chvideo with the newest yt-dlp once a week, and at once when a video search fails the way a YouTube change makes it fail (then it tries that song again). **Update Video Tools** in More Options does it by hand.

**Your own chvideo:** if you've installed chvideo yourself (`uv tool install chvideo`, on the PATH or in `~/.local/bin`), it's used and nothing is set up, unless you choose More Options → **Set Up Video Tools**. `[Videos] ChvideoPath` names a chvideo to use whatever else is there.

On the Library screen, Green and Yellow find a song's video, or a different one (see below). In More Options (Orange): **Music Videos** (on by default; it says "Not Set Up" until there's a chvideo), **Accept Fan Uploads** (old videos are often only on YouTube as fan re-uploads; lyric videos, covers and live versions are still turned down), **Video Quality** (480p by default; Any, 720p or 1080p), and **Videos for Downloads** (finds videos for earlier downloads).

Unpacked charts and Rock Band songs can get a video, both packed CONs and extracted ones (a `songs` folder with `songs.dta` and a folder per song, as many Rhythmverse downloads come). For a Rock Band song, the plugin copies the song's audio out of its mogg (only when the audio isn't encrypted; encrypted CONs, such as official Rock Band songs, are skipped), lets chvideo sync the video to it, and saves the video where YARG plays it: beside a packed CON, or in an extracted song's own folder. The CON itself isn't changed. Chorus Encore's `.sng` files can't take one; Encore charts that have a video come with it when **Encore Videos** is on. For a whole existing library, running chvideo on it directly (`chvideo auto <your songs folder>`) is quicker; the Library screen's No Video list can also do it in the background, one song at a time. Details: [docs/VIDEOS.md](docs/VIDEOS.md).

**Find Different Video** needs a chvideo that can leave a video out (`--skip-video`). The tools the plugin sets up have it. A chvideo you installed yourself needs Crono141's copy until it's in chvideo itself: `uv tool install --force git+https://github.com/Crono141/chvideo@skip-video`. Without it, Find Different Video offers to set up the Song Browser's own tools instead; Delete Video and Find Video still work. An upgraded chvideo is noticed without restarting YARG.

YouTube's terms of service don't allow downloading with third-party tools. The plugin has no YouTube code of its own; it runs chvideo (and yt-dlp, which chvideo uses) only after you've said yes to setting them up, or installed chvideo yourself, and left Music Videos on.

### The Library screen

Quickplay → More Options → **Manage Library** (or click a download's message, or the browser's More Options → **Library**) manages your downloads and your **whole YARG library**, one list at a time. **Blue** picks the list (each shows how many songs it has):

- **In Progress:** queued, downloading, processing (installing and adding it to the library) and finding its video.
- **Failed:** failed or cancelled downloads, kept after YARG restarts, so you can retry them.
- **All Songs:** every song in YARG's library, by artist.
- **Downloaded:** every song you downloaded with the browser, newest first, by month. Songs left in an earlier download folder are listed too.
- **Duplicates:** songs in your library more than once (same artist and title), each set under one header, with who charted each copy.
- **No Video:** songs that could get a music video and don't have one.
- **Hidden:** songs you hid from YARG's library.
- **Removed:** songs you removed, which you can put back.

Each row shows the song and artist, then its status, a filmstrip when the song has a video, and the store it came from. The sidebar has the rest: album art and details, dates, why a download failed or why YARG can't play it, its video (and which YouTube video it is, when the browser added it), and where it is. The search box searches the list you're on.

**Green** (and the sidebar's **Song Actions** button) opens the selected song's actions:

- **Play:** straight to difficulty select, as from Quickplay.
- **Find Video**, or for a song that has one, **Find Different Video** (deletes the video and finds another, leaving out the ones you turned down) and **Delete Video** (deletes it, puts back the song.ini chvideo changed, and remembers not to pick that video again). See [Music videos for downloads](#music-videos-for-downloads) for the chvideo this needs.
- **Hide from Library:** YARG's music library stops listing it; its files stay where they are. **Unhide** brings it back. Hidden songs are taken out of YARG's list each time it sorts, so they stay hidden after restarts and rescans.
- **Remove Song:** moves the song out of your song folders, into a **Removed Songs** folder beside your download folder (or `~/YARG Removed Songs` if YARG scans that). It's gone from the music library at once. On the Removed list, **Put It Back** returns it to where it was, and **Delete for Good** deletes it (Orange: **Empty Removed Songs**). A Rock Band CON is one file holding all its songs, so removing one of its songs removes the whole pack; it asks first.
- **Download Again:** fetches the song again and installs it over the copy you have, for a download YARG can't play (it may have been damaged on the way) or one you want fresh.
- **Find Other Charts:** the browser, searching both stores for the same artist and title, for when a chart itself is the trouble.
- **Retry Download**, **Cancel Download**, **Open Song Folder**, **Open Song Page**.

**Yellow** is the video button: Find Video, or for a song with a video, Find Different Video or Delete Video. **Orange** has the list's options: Find All Their Videos on the No Video list (chvideo does one at a time, about a minute each), Videos for Downloads, Clear Failed List, Unhide All, Empty Removed Songs, Change Download Folder, the video tools, and Back to Song Browser. Popups ask in one short line; the details come in a message beside them. **Red** clears the search, then goes back.

A download is only announced once it can be played: when Music Videos is on, its video is found first, then it's added to the library. A video added or deleted later is fine too: the song is scanned again by itself, so it keeps playing without a rescan.

**Changing the download folder** when the old one has downloads asks what to do with them: **Move Them** moves every download to the new folder (and takes the old folder out of YARG's song folders once nothing else is in it), **Keep Them There** leaves them where they are (the old folder stays one of YARG's song folders, and the Library still lists them as downloads) and puts new songs in the new folder.

### After a YARG update

When the YARC Launcher updates (or verifies) YARG, it replaces the whole YARG folder, which **removes BepInEx, every plugin and all their settings**. Your downloaded songs are outside the YARG folder and are never touched.

The installer keeps a copy of each install's `BepInEx/plugins` and `BepInEx/config` (so other plugins, such as the on-screen keyboard, and their settings too), and can put everything back by itself:

| | How it notices an update | When the copy is refreshed |
|---|---|---|
| Windows | A hidden watcher, started at logon by a per-user scheduled task ("YARG plugins auto-reinstall", no admin rights needed), sees the launcher change the install and reinstalls once it has finished. It also checks every 30 minutes. | At each check while everything is installed |
| Linux | A systemd user service starts when the launcher changes an install, and every 30 minutes and at login; the app shortcut also checks every time you start YARG. | When you quit YARG from the shortcut, and at each check |

Without the automatic reinstall, just run the installer again after an update. The installer's own files (its copy of itself and of every plugin it installed, the BepInEx download, the saved copies and the log) are in `%LOCALAPPDATA%\YargPlugins` (Windows) or `~/.local/share/YargPlugins` (Linux).

### With the on-screen keyboard

[YARG On-Screen Keyboard](https://github.com/Crono141/yarg-onscreen-keyboard) ships the same installer. Installing both shares one kept copy, one automatic reinstall and one app shortcut, which bring both plugins back after an update; whichever zip you run last updates the shared installer if it's newer. Installs set up by an earlier Song Browser installer (1.0 to 1.2, in `YargSongBrowser`) are moved over the first time the new installer runs, automatic reinstall included.

### Update the plugin

Run the new release's installer the same way. Your settings stay. It replaces its kept copy of itself and the plugin, refreshes the automatic reinstall (Windows: the scheduled task and its watcher; Linux: the systemd units), removes files an older version installed that the new one no longer ships (listed in `installed-files.txt` in the plugin's folder; files you copied there yourself stay), and, on Linux, removes app shortcuts for YARG versions the launcher has deleted.

### Uninstall

- Windows: `powershell -ExecutionPolicy Bypass -File install.ps1 -Uninstall`
- Linux: `bash install.sh --uninstall`

Run from the unzipped release, this removes the Song Browser from the YARG installs you pick and from the saved copies, and stops the automatic reinstall from bringing it back. Once the installer keeps no plugin at all (the keyboard removed too), it turns the automatic reinstall off and removes the app shortcuts. BepInEx, other plugins and your downloaded songs stay. To turn off only the automatic reinstall: `-RemoveAutoReinstall` (Windows) or `--remove-auto-reinstall` (Linux).

Manual install without the installers, and building from source: [docs/INSTALL.md](docs/INSTALL.md).

### Something wrong?

The log is `BepInEx/LogOutput.log` in the YARG folder (rewritten at every start); lines from the plugin start with `[… :YARG Song Browser]`. At startup it checks every YARG internal it uses and switches off just the parts whose internals are missing in your YARG version, saying which in the log. The automatic reinstall writes `auto-reinstall.log` in the installer's folder above.

## Tested YARG versions

| YARG | Hook audit (offline) | In game |
|---|---|---|
| b4513 (nightly) | 118/118 | not yet in game |
| b4509 (nightly) | 118/118 | Crono141, through 0.6.2; 0.7.x to 1.2.0 (no-rescan downloads, Chorus Encore, the combined search) not yet; Linux installer and both stores browsing: yes |
| v0.15.0 (stable) | builds; the Song Browser page is nightly-only | no |

## Build

Needs the .NET SDK 8 or newer and an installed YARG to compile against (its `YARG_Data/Managed`; nothing from YARG is committed or shipped).

```bash
cp local.props.example local.props   # then set YargManagedDir to <YARG folder>/YARG_Data/Managed
```

```bash
dotnet build src -c Release
```

```bash
installer/package.sh                  # dist/YargSongBrowser-<version>.zip: both installers and the plugin
```

Checks:

```bash
dotnet test tests                                                    # sources, parser, sorting, downloads (no game needed)
```

```bash
dotnet run --project tools/HookAudit -- "<YARG folder>/YARG_Data/Managed"   # every YARG internal used, offline
```

```bash
dotnet run --project tools/RefCheck -- src/bin/Release/netstandard2.1/YargSongBrowser.dll "<other YARG folder>/YARG_Data/Managed"
```

The song source and downloads also work from a terminal, through the plugin's own code:

```bash
dotnet run --project tools/SongQuery -- search "Iron Maiden" --instrument drums
```

```bash
dotnet run --project tools/SongQuery -- download "Iron Maiden" --instrument drums --pick 3
```

```bash
dotnet run --project tools/SongQuery -- search "Iron Maiden" --source encore
```

## Layout

- `src/Plugin.cs`: BepInEx entry point, config and startup checks.
- `src/UI/Library/`: the Song Browser page, a clone of YARG's music library page driven by the plugin (list, sidebar, popups); `src/UI/MenuEntry.cs`: its main-menu entry. `src/Browse/`: the result list (paging, ranking, hiding CONs) and row text, without Unity, tested in `tests/`.
- `src/Game/BrowserServices.cs`: the source, results and download queue, kept for the whole session.
- `src/Game/`: everything that touches YARG. `HookTargets.cs` lists every YARG internal used; `HookChecker.cs` checks them; `YargProbe.cs` reads YARG's public state.
- `src/Sources/`: song sources behind one interface (`ISongSource`: search and download), the shared models and the disk cache. `src/Sources/Rhythmverse/`: the Rhythmverse source (its website API client, parser, dictionary and downloader). `src/Sources/Encore/`: the Chorus Encore source (docs/ENCORE.md). `src/Manage/`: the Library screen's lists, the player's choices (hidden and removed songs, videos turned down) and its file work (removing, restoring, deleting videos, moving downloads). `src/Downloads/`: the download queue, installer, installed-songs index and the CON external-processing hook (`IConConverter`, loaded from the colocated `RbCon2Yarg.dll` - docs/LIBRARY.md), the same for every source. None of these reference Unity or YARG; all are tested in `tests/`.
- `tools/HookAudit/`: the offline hook check. `tools/RefCheck/`: checks a built DLL binds to another YARG install. `tools/SongQuery/`: searches and downloads from a terminal, through the plugin's own code.
- `installer/`: the Windows (`install.ps1`, run by the `.bat`) and Linux (`install.sh`) installers, and `package.sh`, which builds the release zip.
- `docs/HOOKS.md`: YARG's hook points and how they differ between versions. `docs/INSTALL.md`: installing by hand. `docs/UI.md`: the page and its controls.
- `docs/TEXT-INPUT.md`: how the browser works with the on-screen keyboard plugin ([Crono141/yarg-onscreen-keyboard](https://github.com/Crono141/yarg-onscreen-keyboard)). `docs/PLUGIN-MANAGER.md`: notes on a separate tool that reinstalls BepInEx and plugins after YARG updates (the installers now do this for their own installs). `docs/LIBRARY.md`: where downloads go, single-folder scans, CON files. `docs/PREVIEWS.md`: song previews from Deezer.
- `reference/`: prior-art repos cloned for reading (git-ignored).

## Built on the work of

- [YARG](https://github.com/YARC-Official/YARG) by YARC (LGPL-3.0): the game this extends. The plugin doesn't change or redistribute it.
- [BepInEx](https://github.com/BepInEx/BepInEx) and [HarmonyX](https://github.com/BepInEx/HarmonyX): the mod loader and patching library.
- [YargNetplay](https://github.com/Johnnycyan/YargNetplay) by Johnnycyan (MIT): the template for the in-game half: pages cloned from YARG's own menus, the main-menu entry, adding songs to the library without a rescan, toasts, and the installers (finding launcher installs, the pinned BepInEx download, the auto-reinstall).
- [YARG-Setlist-Bridge](https://github.com/d4g/YARG-Setlist-Bridge) (Unlicense): building against an installed YARG, and switching features off when YARG's internals change.
- [YARGLE](https://github.com/djrobson5/YARGLE) by djrobson5 (MIT): the Rhythmverse source's response parsing is adapted from it; also the reference for downloads, duplicates and CON reading.
- [LemmeGetThatSong](https://github.com/shawkin6cbu/LemmeGetThatSong) (MIT): container detection by magic bytes, CON unpacking, Rhythmverse and Encore search.
- [YASS](https://github.com/DevPrice/YASS) by DevPrice (Unlicense): reading `songcache.bin` and YARG's data paths.
- [Chorus Encore](https://www.enchor.us) and its chart authors: the second store. Its search API was read from its own website; no code was copied.
- [yarg-browser](https://github.com/pboutin/yarg-browser) by pboutin (no license): reference only, for request shapes.
- [Rhythmverse](https://rhythmverse.co) and its chart authors, whose work this browses. The browser shows each song's charter and opens its Rhythmverse page.
- [Deezer](https://www.deezer.com): the 30-second previews, from its public search API.
- [chvideo](https://github.com/shrunbr/chvideo) by shrunbr (MIT): finds, syncs and adds the music videos. It's installed separately and run as its own program; none of its code is in the plugin.

[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) lists which files started from another project's code.

## License

MIT, see [LICENSE](LICENSE).
