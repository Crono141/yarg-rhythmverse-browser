# Music videos for downloads

Since 1.3.0 (Crono141, 2026-12-21), each downloaded song that comes without a video can get its music video, synced to the chart, from [chvideo](https://github.com/shrunbr/chvideo) (MIT). chvideo is a separate program the player installs. The plugin only starts it; none of its code is in the plugin, and the plugin never talks to YouTube itself.

## What happens

1. A download finishes and is installed (`Installed`, not `AlreadyInstalled`).
2. If **Find Music Videos** is on (`[Videos] FindForDownloads`, default on), chvideo is installed, and the song's folder holds an unpacked chart (a `song.ini`) with no video, the folder is queued (`Plugin.FindVideo`).
3. `VideoFinder` (`src/Downloads/VideoFinder.cs`) runs `chvideo auto "<song folder>" --yes [--allow-unofficial] [--min-height N]`, one song at a time, at below-normal priority, off Unity's main thread. Pointed at one song folder, `chvideo auto` treats it as a library of one song (checked with chvideo 1.x: "Library: 1 songs, 1 without a video").
4. chvideo searches YouTube for the official music video, turns down lyric videos, covers, live versions and so on, checks by audio that the video is the chart's recording, syncs it, and saves `video.webm` (VP8, which YARG plays on every platform) in the song folder, setting `video_start_time = 0`.
5. chvideo exits with 0 whether or not it found a video, so the plugin decides by whether the folder now has a video (`SongVideos.HasVideo`: `bg`, `background` or `video` with `.mp4`, `.mov`, `.webm` or `.mkv`, as YARG.Core's `SongEntry` looks for). The reason for a miss is chvideo's own plan line (`... -> FAILED: <reason>`).
6. The result is a toast ("Added a music video to ..." or "No music video for ...: <reason>"). After a video is added, the download folder is rescanned into the library. chvideo's full output is kept in `BepInEx/cache/YargSongBrowser/video-logs/<song>.log`.

**Not for:** `.sng` files (Chorus Encore) and Rock Band CONs, which are single files with nowhere to put a video. Chorus Encore charts that have a video come with it when **Download Video Backgrounds** is on.

## Settings (More Options, or `[Videos]` in the plugin's config)

| Setting | Default | |
|---|---|---|
| Find Music Videos (`FindForDownloads`) | On | Reads "chvideo Not Installed" when chvideo isn't found. |
| Accept Fan Uploads (`AcceptFanUploads`) | On | chvideo's `--allow-unofficial`: old videos often exist only as fan re-uploads. Lyric videos, covers and playthroughs are still refused, and the audio must match. |
| Minimum Video Quality (`MinimumHeight`) | 480p | chvideo's `--min-height`; Any / 480p / 720p / 1080p. Crono141 got a 384x240 video without it. |
| `ChvideoPath` | empty | Where chvideo is, if it isn't found on the PATH or in `~/.local/bin` (where `uv tool install` puts it; a game started from a launcher may not have that folder on its PATH). |

**Find Videos for Earlier Downloads** queues every unpacked chart in the download folder that has no video.

**Flatpak:** inside a Flatpak sandbox the host's programs aren't visible, so the plugin runs chvideo through `flatpak-spawn --host`. That only works if the sandbox is allowed to talk to the host (`org.freedesktop.Flatpak`); otherwise the toast says chvideo couldn't be started. Not yet tried.

## Whole libraries

Not done in game: a first pass over a large library takes hours (YouTube rate limits, and VP8 encoding is heavy), which would make the game stutter. Run `chvideo auto` on the library directly; see chvideo's README, including `--plan`, `--allow-unofficial`, `--min-height` and the block list.

## YouTube

YouTube's terms of service prohibit downloading with third-party tools, as chvideo's own README says. The plugin includes no downloader; it starts a tool the player installed and switched on.
