# Song previews

30-second previews of the selected song in the Song Browser, from **Deezer's public API** (api.deezer.com: no account, no key). Crono141's choice, 2026-12-20, after YouTube was ruled out: getting audio out of YouTube needs tools that break its terms of service and break often.

## Lookup (`src/Previews/`, Unity-free, tested)

1. The chart's artist and title, with bracketed parts dropped ("Aces High (2x Bass Pedal)" is "Aces High", "ZZ Top (WaveGroup)" is "ZZ Top").
2. An exact search, `artist:"Iron Maiden" track:"Aces High"`; if nothing matches, a plain one, `Iron Maiden Aces High` (finds "800 db cloud" for "800db cloud" and censored titles the exact search misses).
3. `PreviewMatch.Pick` takes the result with the same artist and title (case, accents, punctuation, spacing, "feat." parts and brackets ignored), preferring the studio recording: a remaster is fine; live, remix, instrumental, karaoke, acoustic, cover and demo versions only if nothing else matches, or if the chart's own title is that version. Deezer's `title_short` and `title_version` fields separate the bare title from the version tag.
4. The clip (`preview`, an MP3, 128 kbps, about 470 KB, on `cdnt-preview.dzcdn.net`) is downloaded. Only `https` links on `*.dzcdn.net` are fetched.

**Caching:** preview links carry an expiry token, so the audio is cached (30 days), not the link. "No preview" is cached for 7 days, but only when Deezer answered; if it was unreachable, the next selection asks again. One request at a time.

**Coverage, checked live:** 9 of the 12 most-downloaded Iron Maiden charts found a preview; the other 3 aren't on Deezer at all (only 8-bit, karaoke and tribute versions, which are rejected). `dotnet run --project tools/SongQuery -- preview --search "text"` shows the hit rate for any search.

## Playback (`src/UI/Library/PreviewPlayer.cs`)

As YARG's own library preview (`YARG.Core.Audio.PreviewContext`): after the selection rests 0.9 s (YARG waits 0.6 s), the MP3 is loaded through `GlobalAudioHandler.LoadCustomFile(name, stream, speed, volume)` (the mixer owns the stream), then `SetPosition(0)`, `FadeIn(volume, 1 s)`, `Play()`, a fade out at the end, and again, until the selection moves; then a 0.3 s fade and `Dispose()`. Audio calls run off the main thread, as YARG's do. Volume is the player's `SettingsManager.Settings.PreviewVolume`. The page's navigation scheme already turns YARG's menu music off.

## Privacy

Each song the player stops on sends its artist and title to Deezer (once per song, then cached). The config `[Previews] Enabled` and More Options' "Song Previews" switch it off.
