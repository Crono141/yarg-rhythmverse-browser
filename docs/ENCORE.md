# Chorus Encore

[Chorus Encore](https://www.enchor.us) is a search engine for community charts (Clone Hero and YARG), mostly hosted on Google Drive and served by Encore as single `.sng` files. It's the Song Browser's second store, after Rhythmverse (Crono141, 2026-12-20). Code: `src/Sources/Encore/`.

Everything below was read from Encore's own web app (`www.enchor.us`, its `main.*.js`) and checked with a handful of requests on 2026-12-20. Saved answers: `tests/fixtures/encore-search-iron-maiden.real.json` and `tests/fixtures/encore-browse.real.json`. Neither site has a `robots.txt` (both answer it with their app page).

## Search

`POST https://api.enchor.us/v1/search`, JSON body, answers `201` with JSON:

```json
{"search":"Iron Maiden","page":1,"instrument":null,"difficulty":null,"drumType":null,"drumsReviewed":false,"source":"website"}
```

- `search`: the text; `*` lists every chart, **newest first** (by `modifiedTime`). That's how the Song Browser browses Encore.
- `page`: from 1. **Always 10 charts per page**; there's no page size.
- `instrument`: one of `guitar`, `guitarcoop`, `rhythm`, `bass`, `drums`, `keys`, `guitarghl`, `guitarcoopghl`, `rhythmghl`, `bassghl`, or null. Only one. There's no vocals or pro guitar filter.
- `difficulty`: `expert`, `hard`, `medium`, `easy` or null.
- No sort. Search results come in Encore's order of relevance. (`/v1/search/advanced` takes separate name, artist, album, genre, year and charter fields and more filters, and its `sort` is always null in the site's code; the browser doesn't use it.)
- Answer: `{ found, out_of, page, data: [chart...], search_time_ms }`. `found` is the number of matches.
- The site backs off on `429` and on typing; the browser only searches when the player submits.

The Song Browser sends the rarest of the chosen parts that Encore can filter (keys, then drums, bass, guitar) and checks the others on each chart as the page arrives (`EncoreClient.KeepCharted`), so a page can show fewer than 10. Paging goes on while Encore returns charts.

## A chart

The fields the browser reads (`EncoreParser`):

| Field | Use |
|---|---|
| `md5` | The file's id and name on the file server |
| `encoderVersion` | 0: file at `files.enchor.us/<md5>.sng`; n > 0: `files.enchor.us/charts/v<n>/<md5>.sng` |
| `hasVideoBackground` | true: there's also `…/<md5>_novideo.sng`, the same chart without the video (e.g. 104 MB with, 10 MB without) |
| `name`, `artist`, `album`, `genre`, `year`, `charter` | As shown |
| `song_length` | Milliseconds |
| `albumArtMd5` | Art at `files.enchor.us/<albumArtMd5>.jpg` |
| `diff_guitar`, `diff_bass`, `diff_drums`, `diff_keys`, `diff_vocals`, `diff_band`... | Tiers, -1 for no part |
| `notesData.instruments`, `notesData.hasVocals` | Parts charted (some have no tier) |
| `icon` | The source game, in YARG's own icon names (`rb2dlc`...) |
| `packName` | The pack it came from |
| `modifiedTime` | ISO time; stored as `yyyy-MM-dd HH:mm:ss` like Rhythmverse's dates |
| `chartHash` | Encore's hash of the chart |

There are no download counts, thanks, sizes, ratings or song pages, so Encore rows show "-" for thanks and downloads, and the sidebar has no "Open Song Page" for them. In a search sorted by Most Downloaded or Most Thanked, Encore's songs can't be placed among Rhythmverse's, so they're dealt in between, one after each Rhythmverse song, in Encore's own best-match order (`StoreResults.Merge`).

## Downloads

The browser fetches the `.sng` straight from `files.enchor.us` (as the site's "Download" does, through its `/download` page) and stores it as it is: YARG reads `.sng` files (checked with YARG.Core's scanner: `SngEntry`). The file is named the way the site names it: `Artist - Song (Charter).sng`.

**Video backgrounds:** on by default, as on the site. More Options → "Download Video Backgrounds: Off" (config `[Downloads] VideoBackgrounds`) takes the `_novideo` copy instead.

## YARG Charts

[yargcharts.com](https://www.yargcharts.com) was the third store in the handoff. It turned out to be another front end on **Rhythmverse's own catalog**: its `/api/songs?q=...&page=...&sort=update_date|DESC` answers with Rhythmverse's file ids, art and download links (every song checked, 2026-12-20). Searching Rhythmverse already covers it, so it isn't a separate store (Crono141, 2026-12-20).
