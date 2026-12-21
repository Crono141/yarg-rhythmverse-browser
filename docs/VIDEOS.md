# Music videos for downloads

Since 1.3.0 (Crono141, 2026-12-21), each downloaded song that comes without a video can get its music video, synced to the chart, from [chvideo](https://github.com/shrunbr/chvideo) (MIT). chvideo is a separate program the player installs. The plugin only starts it; none of its code is in the plugin, and the plugin never talks to YouTube itself.

## Setting up the tools (1.6.0)

Crono141 (2026-12-21) wanted machines to need nothing installed by hand, a small zip, and a way to update yt-dlp when YouTube breaks it, without bundling: the plugin sets up a venv itself, after asking. `VideoTools` (`src/Downloads/VideoTools.cs`, tested with stand-ins in `tests/VideoToolsTests.cs`; checked for real on Linux: uv 0.14 installed Python 3.13 and chvideo from the fork, `--skip-video` detected, update reinstalled, 442 MB with the system's FFmpeg):

1. **Ask.** `VideoToolsSetup.Offer`: when the player wanted a video (Find Video, Find Different Video, Music Videos with none set up) the page asks in its popup (Set Up / Not Now); after a download, a toast to click, once a session, and never after Not Now (`[Videos] SetupDeclined`).
2. **uv**: the static (musl) Linux build or the Windows zip, from `github.com/astral-sh/uv/releases/latest/download/`, unpacked with SharpCompress into `YargPlugins/tools/video/` (the shared plugin data folder, not YARG's, which updates wipe).
3. **chvideo**: `uv tool install --force --python 3.13 "chvideo @ https://github.com/Crono141/chvideo/archive/refs/heads/skip-video.zip"`, with uv's folders all inside the tools folder (`UV_TOOL_DIR`, `UV_TOOL_BIN_DIR`, `UV_PYTHON_INSTALL_DIR`, `UV_CACHE_DIR`), `UV_PYTHON_PREFERENCE=only-managed` so the system's Python is never used, and `UV_NO_CONFIG` so the player's uv settings don't apply. A GitHub archive, so git isn't needed. uv's cache is cleaned after.
4. **FFmpeg**: chvideo calls `ffmpeg` and `ffprobe` by name. If the system's `ffmpeg -encoders` lists `libvpx` (VP8) and `ffprobe` runs, those are used; otherwise BtbN's static LGPL build (`ffmpeg-master-latest-{linux64,linuxarm64,win64,winarm64}-lgpl`) is unpacked to `tools/video/ffmpeg/` and put first on chvideo's `PATH` (`VideoTools.RunEnvironment`); it's checked for VP8 too.
5. **`tools.json`** records when, which chvideo, and which FFmpeg. `BrowserServices.Videos` uses these tools unless `[Videos] ChvideoPath` names another chvideo; they run directly even in a Flatpak sandbox, since everything is in a folder the plugin can reach.

**Updates** (`[Videos] UpdateToolsAutomatically`, on by default): `uv tool install --force --reinstall --upgrade` with the same source, weekly (checked before a run, `IVideoToolsUpkeep.BeforeRun`), and once a session when a run that added nothing shows the signs of a YouTube change (`VideoTools.LooksLikeYouTubeChanged`: HTTP 403, "Sign in to confirm", nsig/signature extraction failures, "Requested format is not available"...), after which the song is tried once more. More Options → Update Music Video Tools does it by hand.

## What happens

1. A download finishes and is installed (`Installed`, not `AlreadyInstalled`). Since 1.5.0 that isn't the end: the game moves it on (`Plugin.ProcessDownload`, `DownloadQueue.Advance`) through **Finding Video**, then **Scanning**, then **In Library**, and only then says it's in the library.
2. If **Music Videos** is on (`[Videos] FindForDownloads`, default on), chvideo is installed, and the song's folder holds an unpacked chart (a `song.ini`) or a CON without a video, chvideo runs **before the song is first added to the library** (`VideoFinder.FindAsync`, awaited).
3. `VideoFinder` (`src/Downloads/VideoFinder.cs`) runs `chvideo auto "<song folder>" --yes [--allow-unofficial] [--min-height N]`, one song at a time, at below-normal priority, off Unity's main thread. Pointed at one song folder, `chvideo auto` treats it as a library of one song (checked with chvideo 1.x: "Library: 1 songs, 1 without a video").
4. chvideo searches YouTube for the official music video, turns down lyric videos, covers, live versions and so on, checks by audio that the video is the chart's recording, syncs it, and saves `video.webm` (VP8, which YARG plays on every platform) in the song folder, setting `video_start_time = 0`.
5. chvideo exits with 0 whether or not it found a video, so the plugin decides by whether the folder now has a video (`SongVideos.HasVideo`: `bg`, `background` or `video` with `.mp4`, `.mov`, `.webm` or `.mkv`, as YARG.Core's `SongEntry` looks for). The reason for a miss is chvideo's own plan line (`... -> FAILED: <reason>`).
6. The download folder is then scanned into the library, and one toast says the song is in the library (with its music video, if it got one). The Library screen's sidebar says why a song got no video. chvideo's full output is kept in `BepInEx/cache/YargSongBrowser/video-logs/<song>.log`.

### Why the video comes before the scan (1.5.0)

Crono141 found that a song that got its video after it was in the library wouldn't play until YARG rescanned. chvideo rewrites `song.ini` (it sets `video_start_time`), and YARG refuses to load a song whose `song.ini` changed after it was scanned: YARG.Core's `UnpackedIniEntry.GetChartData` checks the file's last write time (`AbridgedFileInfo.Validate`) and returns nothing when it differs. The song's hash doesn't change, so the plugin's library injection, which goes by hash, kept the old entry.

So a new download gets its video first and is scanned after. For a song that's already in the library (**Find Video** on the Library screen, **Videos for Downloads**), the folder is noted as changed (`DownloadLibrary.MarkChanged`, saved in `BepInEx/cache/YargSongBrowser/downloads-changed.txt`), rescanned, and the library's entry at that place is swapped for the fresh one even though its hash is the same. The note is kept across restarts until YARG's own `songcache.bin` is newer than the change (YARG's full rescan has the fresh entry by then). A CON's video lives beside it and YARG finds it when the song starts, so CONs don't need this.

**Not for:** `.sng` files (Chorus Encore), which have nowhere to put a video. Chorus Encore charts that have a video come with it when **Encore Videos** is on.

## CONs (1.4.0)

Rock Band CONs are kept packed: YARG reads them as they are, and unpacking one gives a `songs.dta` and a `.mogg`, which chvideo can't read either. Instead (`VideoFinder.RunCon`, `src/Downloads/ConAudio.cs`), for each song in a CON without a video:

1. The CON's `songs/songs.dta` is read with **YARG's own CON reader** (YARG.Core's `CONFile.TryParseListings` and `CONFileStream.CreateStream`, through `src/Game/YargConFiles.cs`; hook feature `ConVideos`, so a YARG update that changes them switches CON videos off) and parsed for each song's title, artist and location (`songs/<sub>/<sub>`) by a small reader (`Dta`).
2. The song's `.mogg` is a header in front of plain Ogg Vorbis. Only version 0x0A is unencrypted; anything else is reported as "its audio is encrypted" and left alone (`Mogg.ExtractOgg`). **Nothing is ever decrypted.** The Ogg data is copied into a work folder under `BepInEx/cache/YargSongBrowser/video-work/`.
3. A mogg holds one channel per instrument track (14 in "Blood Brothers"), and chvideo's decoding (FFmpeg `-ac 1`) fails on that many unlabelled channels ("Error while filtering: Invalid argument"). So when the Vorbis header (`Vorbis.Channels`) says more than two, FFmpeg mixes them with `pan=mono|c0=c0+c1+...` into a 32-bit float `song.wav`, which chvideo decodes (checked with chvideo's own loader on the real file: the full 439.9 s).
4. A two-line `song.ini` (title, artist) is written beside it, chvideo runs on the work folder, and the `video.webm` it makes is copied beside the CON as `<sub>.webm`: YARG.Core's `SongEntry.PackedRBCON.LoadExternalBackground` looks there first for that song, by the same `<sub>` (taken from the location the same way). A pack gets one video per song. The work folder is deleted.

Checked here with two real CONs from Rhythmverse and the nightly b4513 YARG.Core, with real FFmpeg and a stand-in for chvideo (YouTube isn't reachable from the build sandbox): "Blood Brothers" (NoobSalad, unencrypted) got `bloodbrothers.webm` beside its untouched CON; "Sweet Child o' Mine" (encrypted) was skipped with that reason. Not yet tried in game.

## Settings (More Options, or `[Videos]` in the plugin's config)

| Setting | Default | |
|---|---|---|
| Music Videos (`FindForDownloads`) | On | Reads "Not Set Up" when there's no chvideo. |
| Accept Fan Uploads (`AcceptFanUploads`) | On | chvideo's `--allow-unofficial`: old videos often exist only as fan re-uploads. Lyric videos, covers and playthroughs are still refused, and the audio must match. |
| Video Quality (`MinimumHeight`) | 480p | chvideo's `--min-height`; Any / 480p / 720p / 1080p. Crono141 got a 384x240 video without it. |
| `ChvideoPath` | empty | Where chvideo is, if it isn't found on the PATH or in `~/.local/bin` (where `uv tool install` puts it; a game started from a launcher may not have that folder on its PATH). |

**Videos for Downloads** queues every unpacked chart in the download folder that has no video.

**Flatpak:** inside a Flatpak sandbox the host's programs aren't visible, so the plugin runs chvideo through `flatpak-spawn --host`. That only works if the sandbox is allowed to talk to the host (`org.freedesktop.Flatpak`); otherwise the toast says chvideo couldn't be started. Not yet tried.

## Extracted CONs (1.6.0)

Crono141's unencrypted "Sweet Child o' Mine" (and three more) were refused: they came from Rhythmverse as zips of an extracted CON, `songs/songs.dta` beside `songs/<sub>/<sub>.mogg`, `.mid` and `gen/`, which YARG lists as `EntryType.ExCON` with `ActualLocation` = `songs/<sub>`. `ExConVideos` (`src/Downloads/ConAudio.cs`) finds such song lists in a download, and `VideoFinder.RunExCon` reads each song's mogg from its folder, with the same unencrypted-only check, mixdown and work folder as a packed CON (`RunMoggSong`, shared). The video goes in the song's own folder as `video.webm`: YARG.Core's `UnpackedConsolePackageEntry.LoadBackground` looks there for `bg`, `background` or `video`, and checks only the `.mid`'s time, so no rescan (`VideoResult.IniChanged` is false). Delete Video deletes it there.

## Any song in the library, and fixing a bad video (1.6.0)

Crono141 got two videos that didn't line up in his first tests and asked to delete a video or fetch a different one, for any song in the library, not only downloads. The Library screen (docs/LIBRARY.md, "The Library screen") does it:

- **Find Video** works on any unpacked chart or packed CON song of YARG's library (`Plugin.FindVideoFor(LibrarySong)`): chvideo runs on the chart's own folder, or for a CON on that one song only (`VideoFinder.FindAsync(folder, name, settings, onlyCon, onlySubName)`: other CONs in the folder and the pack's other songs are left alone). `.sng` files and extracted CONs can't take one.
- **Which video it got:** Crono141's chvideo prints the video under each song in its summary (`        from https://www.youtube.com/watch?v=...`); `Chvideo.InstalledSource` reads it, and the plugin keeps it per song in `library.json` (`LibraryChoices.SetUsedVideo`, keyed by the song's folder, or `<CON path>|<sub name>`). Stock chvideo doesn't print it, so the video is unknown then.
- **Delete Video** (`LibraryFiles.DeleteVideo`): deletes the chart's `bg`/`background`/`video` files, and puts back `song.ini` from `song.ini.chvideo.bak`, the copy chvideo makes before it first edits `song.ini`. For a CON song only `<sub>.*` beside the CON is deleted: a video named for the CON or the folder belongs to every song there, so that one is left (and said). The video the song had is then **turned down** (`RejectUsedVideo`).
- **Find Different Video** deletes the video and runs chvideo with `--skip-video <link>` for every video turned down for that song, so its next-best match is picked. Only a chvideo with that option can (the plugin asks once with `chvideo auto --help`: `VideoFinder.CanSkip`); without it the plugin says so and does nothing, since chvideo would pick the same video again. If the old video wasn't recorded (found before 1.6.0, or by hand), the toast says chvideo may find the same one.
- **After a change**, an unpacked chart's `song.ini` differs from what YARG scanned, so YARG would refuse the song (see "Why the video comes before the scan"). Its folder is marked changed (`DownloadLibrary.MarkChanged`) and, if it's outside the download folder, added to the plugin's scan until YARG's own rescan has it (`DownloadLibrary.ScanFolders`), so the song keeps playing. A CON isn't changed, so it needs nothing.

### `--skip-video` in chvideo

Added on Crono141's chvideo fork ([Crono141/chvideo](https://github.com/Crono141/chvideo), branch `skip-video`), with tests, to go back to chvideo as a pull request: `chvideo auto ... --skip-video <link or id>` (repeatable) drops those results before ranking, and counts them in the "rejected" reasons; the run summary names each song's video. Install it with `uv tool install --force git+https://github.com/Crono141/chvideo@skip-video`.

## Whole libraries

A first pass over a large library takes hours (YouTube rate limits, and VP8 encoding is heavy). Running `chvideo auto` on the library directly is quickest; see chvideo's README, including `--plan`, `--allow-unofficial`, `--min-height` and the block list. In game, the Library screen's No Video list has **Find All Their Videos** (Orange), which queues them all, one at a time at low priority, after asking.

## YouTube

YouTube's terms of service prohibit downloading with third-party tools, as chvideo's own README says. The plugin includes no downloader; it starts a tool the player installed and switched on.
