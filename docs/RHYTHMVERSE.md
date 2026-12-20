# Rhythmverse API, as used

Rhythmverse has no published developer API yet. Its website runs on JSON endpoints that work without signing in, and the plugin's Rhythmverse source uses those, all in `src/Sources/Rhythmverse/` (no Unity or YARG references). Everything here was checked live on **2026-12-19** with `tools/SongQuery`; the saved responses are in `tests/fixtures/*.real.json`. It's undocumented and can change without notice: when it does, save new responses next to the old ones and add tests.

Rhythmverse's about page promises a documented, token-based API. The client is built to be swapped for it.

## Etiquette (required)

`robots.txt` disallows everything for every user agent, so the plugin only makes requests a player triggers, never crawls or prefetches beyond the next page, sends one list or search request at a time, and caches pages (10 minutes) and the dictionary (1 day) on disk. It sends a normal browser User-Agent, as the handoff asks. Developers: keep live calls to a handful, like a player would.

## Endpoints (base `https://rhythmverse.co`)

| Method | Path | Use |
|---|---|---|
| POST | `/api/yarg/songfiles/list` | Browse the YARG-compatible catalog, paged and sorted, with filters |
| POST | `/api/yarg/songfiles/search/live` | The same plus `text`; **needs 3+ characters**, so shorter text browses the list instead |
| GET | `/api/yarg/dictionary/list?_=<timestamp>` | Labels for filter codes; without the cache-buster it sometimes returns HTML |
| POST | `/api/yarg/filters/list/for_form` | Which filters exist, and their control type |

POSTs are form-encoded. The client also sends `X-Requested-With: XMLHttpRequest` and a JSON `Accept`, like the site's own pages.

Filtering by format isn't possible: `gameformat=ch` is refused with "Parameter 'gameformat' is not accepted at this path" (tried 2026-12-19). The browser ranks and hides CONs itself.

Request fields: `sort[0][sort_by]`, `sort[0][sort_order]` (`DESC`/`ASC`), `data_type=full`, `page` (from 1), `records` (1-100), `text` (search only), and filters as plain top-level fields (`instrument=drums`; several values as `genre[]=metal&genre[]=rock`).

### Sorting

The site's own browse page offers these (its `<option value="field|ORDER">` list), and all work on the YARG list endpoint (checked live 2026-12-19, correcting an earlier note that title and artist were ignored):

| `sort_by` | Result | Browser label (YARG's words) |
|---|---|---|
| `update_date` | last updated first (the default) | Date Added |
| `downloads` | most downloaded first | Most Downloaded |
| `title` | plain text order: titles starting with punctuation, then A-Z; non-Latin scripts last | Song |
| `artist` | A-Z | Artist |
| `author` | charter A-Z (names starting with symbols first) | Charter |
| `length` | by `song_length`; endless setlists (32767 s) at the long end | Duration |
| `release_date` | roughly by release year; not strict | Year |

**The sort uses the file's own fields** (`file_artist`, `file_title`...), not the song's. Files whose own field is empty come first: sorting by artist, the first page started with School of Rock, The Cure, Electric Six and Blink-182 (all with `file_artist: null`), then `10 Years`, `100 gecs`... The browser therefore keeps what it has loaded sorted by the song's own values (`src/Browse/SongOrder.cs`) and uses the server's order only for which songs arrive next. A song that sorts past the last song of the newest page (how far the server's paging has got) is held back until the pages reach its place, so each page only adds rows below what's shown (0.5.1; before that, Crono141 saw the list grow above where he was reading, and the same songs at the bottom over and over). **Search (`search/live`) pages correctly but barely sorts.** Each request takes 3 to 5 seconds whatever the page size (25: 3.8 s, 50: 4.7 s), so the browser asks for 25 at a time.

With `title` ascending, the first rows are files with no song data at all (`data: null` or `{}`); the parser leaves those out. Album, genre and source can't be sorted by; genre can be filtered.

### Instrument filters

`instrument[]=guitar&instrument[]=bass&instrument[]=drums&instrument[]=vocals` returns only files with **all** of those parts (checked on 100 rows: none lacked one). 41,831 files have the four; 16,073 also have keys. The site's own `fullband=1` checkbox gives 11,873 files, all of which have keys too, so it isn't "the four band parts". The browser's default, Full Band, is the four-part list; Full Band + Keys adds keys.

## Response

`{ status: "success", data: { records: { total_available, total_filtered, returned }, pagination: { start, records, page }, songs: [ { data, file } ], _debug_timing_ms } }`

- **No results is `songs: false`**, not an empty list.
- Numbers often arrive as strings (`pagination.records: "10"`), and fields are often missing or null. The parser coerces every field on its own (YARGLE's approach).
- `total_available` was 207,423 YARG-compatible files; a plain browse matched 142,435 of them (the list endpoint applies some default filtering).
- Some rows have an empty artist and title. They still have a file id and are kept; the browse page should show them sensibly.

`data` is the song (aggregated across all its versions): `song_id`, `artist`, `title`, `album`, `year`, `genre`, `subgenre`, `song_length` (seconds), `album_art` (site-relative path), `diff_*` for every instrument any version has, ranks, ratings, and more.

`file` is one chart file:

| Field | Notes |
|---|---|
| `file_id` | 32 hex characters. Rows without one are skipped |
| `charter` | often **null**: then use `author.name` |
| `author` | an **object**: `{ member_id, id, author_uuid, name, shortname, ... }` |
| `user` | uploader's short name |
| `gameformat` | `rb3xbox` (Rock Band CON), `ch` (Clone Hero zip/7z), `rv`, ... |
| `size`, `downloads` | numbers (sometimes strings) |
| `diff_*` | **use these, not the song's**: only the instruments this file has. -1 = not charted. Higher = harder (0 to 6/7 seen) |
| `difficulties` | per instrument, which of e/m/h/x exist: `{ drums: { e: 1, m: 1, h: 1, x: 1, all: 1 } }` |
| `upload_date`, `release_date`, `record_created` | `0000-00-00 ...` is a placeholder |
| `file_updated` | for update detection |
| `gamefile_hash`, `gameplay_file_hash` | Rhythmverse's hashes of the file |
| `download_url` | site-relative, e.g. `/download_file/<user>/<file_id>/<name>` |
| `download_page_url_full` | the **download page** (`/download/<file_id>`) |
| `file_url` | the song file's own page (`/songfile/<file_id>`): link this to credit the charter |
| `external_url` | set (often Google Drive, sometimes with spaces around it) when the file isn't hosted on Rhythmverse |
| `file_title`, `file_artist`, ... | the file's own copy of the song fields; the parser falls back to them |
| `deleted`, `hidden`, `retired`, `withdrawn_notice`, `wip` | present; not used yet. Check what they mean before showing or hiding files by them |

In the "Iron Maiden" + drums sample, **5 of 10 files were on Google Drive** (4 folders, 1 single file), far more than the handoff's 9% from a general browse. Google Drive support matters more than expected for searches of older catalog songs.

## Downloads (checked 2026-12-19)

- The file's `download_url` (made absolute) answers with **the file itself**: HTTP 200, `application/octet-stream`, a `Content-Length` matching the API's `size`. No cookie or download page needed.
- **Range requests are ignored** (a request for 64 bytes got the whole 8 MB file), so a broken download can't resume: it starts over.
- Fallback, as YARGLE does it: `GET /download/<file_id>` (the download page) carries the real link in a `window.location = "..."` script and has a short countdown, which the downloader waits out. Used only when `download_url` is missing or answers with a web page.
- The **most-downloaded file on the site** ("Sweet Child o' Mine", a CON by Farottone) has encrypted audio; YARG rejects it. Nothing in the API says so beforehand (`encoding` is the text encoding, e.g. latin1; `audio_type` is single/full/partial/karaoke).
- File ids aren't always 32 hex characters: older ones look like `5173c1db265c0`.

## Dictionary

`data.filters.<key>` maps codes to labels: `genre` (29), `rating`, `gender`, `vocal_parts`, `instruments_list` (bass, drums, guitar, guitar_coop, keys, probass, proguitar, prokeys, vocals), `audio`, `audio_type`, `song_length` (short_range ... epic_range), `difficulties` (e/m/h/x → Easy ... Expert), `vocals`, `decade`, `year`, `update_policy`. `data.filters.gameformats.<format>` describes each format; `yarg.instruments` lists YARG's instruments. `data.game_specific.difficulties` names the four difficulties. No tier names for the numeric difficulties.

`RhythmverseDictionary` types the useful parts: `Labels(key)`, `Instruments`, `YargInstruments`, `GameFormats`.

## Filters list

`data.types.<key>` is the control the site uses: `select2` (genre, instrument, decade, difficulties, rating, song_length, tier, tierinstrument, vocal_parts, audio, gender), `checkbox` (fullband, analysis flags), `input`, `radio` (vocals), or null (artist, album, author, year, source, group).

## Trying it

```bash
dotnet run --project tools/SongQuery -- search "Iron Maiden" --instrument drums
```

```bash
dotnet run --project tools/SongQuery -- search --sort downloads --records 10
```

```bash
dotnet run --project tools/SongQuery -- dictionary
```

`--save file.json` writes the raw response (for a new test fixture) and skips the cache.

## Chart quality (checked 2026-12-19)

There's no star rating for charts. What each file does carry:

| Field | Meaning | Used |
|---|---|---|
| `thanks` | players' thanks (likes) for this file; 0 to a few hundred | rows ("15 Thanks"), sidebar, best chart first |
| `downloads` | downloads of this file | sidebar, best chart first; Most Downloaded sorts the whole catalog |
| `difficulties` | per part, which of `e`/`m`/`h`/`x` exist; `{}` or `[]` when not charted | "All Difficulties" or "Expert Only" |
| `has_reductions` | 1 when easier difficulties were charted | fallback for the above |
| `audio_type` | `full` (multitrack), `partial`, `single`, `karaoke` | "Multitrack" |
| `data.versions_all` | how many other charts of the same song exist | "3 Other Charts of This Song" |
| `game_completeness` | per format, not per chart: every `ch` file is 60, every `rb3xbox` 100 (the dictionary's `gameformats.<fmt>.completeness`) | no |
| `completeness` | 1 to 6, meaning undocumented | no |

Sorting by `thanks` (or `file_thanks`) isn't supported: the list comes back in no clear order. So "most thanked" can only order charts the browser has loaded: the browser offers a Most Thanked sort for searches only (100 results per request; `search/live` accepts 100), and between charts of the same song it lists formats YARG can always play first, then the most thanked, then the most downloaded (`SongOrder.BetterChartFirst`).

## External and store-only files (checked 2026-12-20)

In a sample of 300 files (pages of the most-downloaded, newest and title sorts), 142 had an `external_url`:

| Host | Files | What |
|---|---|---|
| drive.google.com | 129 | community charts (files and folders) |
| www.mediafire.com | 5 | community charts |
| www.dropbox.com | 1 | community chart (`?dl=0` page) |
| www.filehosting.org | 1 | community chart |
| marketplace.xbox.com | 4 | official Harmonix DLC (uploader `source_harmonix`) |
| `none` | 2 | official Harmonix DLC, no link at all |

`source_activision` files are Guitar Hero songs converted to Rock Band (`/download_file/ghtorb3/...`) and download normally. The parser marks a file `StoreOnly` when its `external_url` or `download_url` goes to a store host (xbox.com, microsoft.com, playstation.com, nintendo.com, steampowered.com, apple.com) or is `none`; the browser always hides those and counts them in the header ("STORE-ONLY HIDDEN"). Community hosts stay.

**Google Drive and Dropbox download in game (0.6.0, `src/Sources/FileHosts/HostedFiles.cs`):**

- A Drive file: `https://drive.usercontent.google.com/download?id=<id>&export=download` serves it (checked live: a 23.8 MB RAR5 chart). Big files get Drive's "can't scan this file for viruses" page instead; its `download-form` (action plus hidden `id`, `export`, `confirm`, `uuid`) gives the address that serves the file. A quota or sign-in page becomes a message for the player.
- A Drive folder: `https://drive.google.com/embeddedfolderview?id=<id>` lists a public folder without signing in (`flip-entry` blocks: id, link, title; links with `/folders/` are subfolders). Checked on 5 folders: 4 were one loose chart (`song.ini`, `notes.chart` or `notes.mid`, audio, art). A loose chart's files are fetched one by one and stored in a zip for the installer. A folder with one archive or CON gives that file; a multi-song folder gives the entry named after the song, or opens in the browser.
- Old Drive links with a `resourcekey` answer 401 to the folder view; they open in the browser.
- Dropbox: the link with `dl=1` serves the file. A dead link answers with Dropbox's error page, reported as a failure.
- MediaFire and other hosts open in the browser ("Open Link").

Both test charts (Run To The Hills from a folder, When The Wild Wind Blows from a RAR) installed and were accepted by YARG's own scanner (nightly YARG.Core).

