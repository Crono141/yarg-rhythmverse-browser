# Song Browser UI

Crono141, 2026-12-19, after using 0.2.0 (the Profiles-page layout): the browser should look and work like YARG's **music library**, not the Profiles page.

## What Crono141 asked for

- **The music library's layout:** search bar on top, the sort header ("SORTED BY SONG · 20 SONGS"), the song list with section headers, the sidebar on the right with album art, source, charter, album, genre, year, length, content rating and the instrument difficulty rings.
- **Sort the same way, in the same words** as the music library.
- **The sidebar shows everything before downloading**, filled from the song source as the player browses, album art included. The green button says **Download Song** where the library says Play Song.
- **Settings move out of the page**, probably under the orange button's hold, which is "More Options" in the music library.

## How it can be built (checked against YARG's nightly code)

- The music library is `MusicLibraryMenu : ListMenu<ViewType, SongView>`. `ListMenu<,>` is a public abstract generic class: it pools `SongView` row objects, scrolls, and asks its subclass for the rows (`CreateViewList()`). `ViewType` (one row's data: primary and secondary text, icon, side text, stars, favorite, click) is public and abstract.
- So the plugin can **clone the music library page** (as it now clones Profiles) and swap `MusicLibraryMenu` for its own `ListMenu<ViewType, SongView>` subclass, copying over the three serialized fields it needs (`_viewObjectPrefab`, `_viewObjectParent`, `_scrollbar`). Rows are the plugin's own `ViewType` subclasses (a song from a source, a section header, the sort header), so they are drawn by YARG's own `SongView` with YARG's fonts, selection, marquee and scrolling.
- **Sidebar:** YARG's `Sidebar` fills itself from a library `SongEntry`, which a not-yet-downloaded song doesn't have. The plugin fills the same objects itself (`_album`, `_source`, `_charter`, `_genre`, `_subgenre`, `_year`, `_length`, `_albumCover`, the rings containers, the play button) by reflection. Difficulty rings are YARG's `DifficultyRing` prefab with `SetInfo(asset, Instrument, PartValues)`; the source's per-instrument difficulty (Rhythmverse's `diff_*`, 0 to 6) goes in as the intensity.
- **Data from Rhythmverse, before download:** title, artist, album, genre, subgenre, year, length, charter, source game (`gamesource`), album art URL and per-instrument difficulties are all in a list response. Album art is fetched for the **selected** song only (a player action) and cached 30 days (`ResponseCache.ArtMaxAge`).
- **Help bar:** the library's own entries: Green "Download Song", Yellow search, Blue "Sort By..." (hold: filters), Orange "More Options" (hold), where the plugin's settings go (download folder, hide CONs, source).
- **Nightly only.** The music library's code differs a lot between v0.15.0 and nightly, and nightly is the target. On stable the menu entry would be left out and the log says why.

## The catch: sorting

YARG sorts its library in memory: Song, Artist, Album, Artist/Album, Genre, Subgenre, Year, Charter, Source, Song Length, Date Added, with a section header per letter or value.

**Rhythmverse's API sorts only two ways server-side: newest (`update_date`) and most downloaded (`downloads`).** `title` and `artist` are ignored (docs/RHYTHMVERSE.md). So "Sorted by Song" over the whole catalog (142,000 songs) can't come from the server, and the plugin can't fetch the whole catalog (no crawling).

What the plugin can do:

- **Browsing everything:** sorted by **Newest** or **Most Downloaded** (named in YARG's style), paged as now.
- **A search or filter result** (e.g. "Iron Maiden", drums): load the result set, then sort and group it exactly like the library (Song, Artist, Album, Year, Charter, Genre, Length...), with the same section headers. Most searches return under a few hundred files.

The handoff's rule is "no pre-fetching beyond the next page". Sorting a result set like the library means loading all of it at once, several pages in a row from one player action. **Crono141 decides** how far that may go (see the open question).

## Open questions

1. How many pages may one player action load to sort a search result like the library? Suggested: up to 3 requests of 100 (300 files), and above that only Newest or Most Downloaded with a note to narrow the search.
2. Drop stable for the browser page? Suggested: yes; keep building on stable, but the page only appears on nightly.

## Order

1. Phase 3 first or the new page first: the new page's sidebar and rows show "In library" and "Can't play: encrypted", which Phase 3 provides. Suggested: build the music-library page now with download states as they are, then Phase 3 fills in the library states.
