# Song Browser UI

**Stores (1.1.0, Crono141, 2026-12-20):** browsing lists one store, picked in More Options → Store (config `[Browse] Store`). A search asks every store and shows their songs in **one list** (1.2.0: one section per store made long searches a long scroll, Crono141), sorted together by the browser; a sort by a count a store doesn't keep deals that store's songs in between (docs/ENCORE.md). Each row ends with its store's icon, the site's own (Rhythmverse's infinity mark, Encore's stacked "CE"), right of the downloads count (`StatsColumn`, from `src/Resources/StoreIcons/`). "More songs..." and coming near the end ask each store with more for its next page, one request each. Browsing Chorus Encore can only list its newest charts, so Sort By offers Date Added only there. Details: docs/ENCORE.md.

**Built in 0.4.0** (2026-12-19): the page is now a clone of the music library page; details in docs/HOOKS.md ("The Song Browser page").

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

## Sorting

YARG sorts its library in memory: Song, Artist, Album, Artist - Album, Genre, Subgenre, Year, Charter, Source, Duration, Date Added, with a section header per letter or value.

Rhythmverse sorts server-side by **Song, Artist, Charter, Duration, Year and Date Added** (plus Most Downloaded), as its own browse page does (docs/RHYTHMVERSE.md; an earlier note that title and artist were ignored was wrong). So the browser offers those, labelled with YARG's own names, and pages through them one request at a time as now. Section headers (A, B, C... or years) can be drawn as rows arrive, since the order is global. Album, Genre and Source can't be sorted by the server, so they aren't offered as sorts; genre can be a filter.

## Filters (Crono141, 2026-12-19)

- **Default: Full Band**, songs with guitar, bass, drums and vocals all charted. **Quick toggle (Orange): Full Band + Keys**, which also requires keys. Single parts and Any are in the parts list. Done on the server (several `instrument[]` fields mean all of them).

## Decided

- **Nightly only** for the music-library page (Crono141, 2026-12-19). The plugin still builds against stable.
- **Sorts:** server-side only, in YARG's words; no bulk fetching.

## Order

1. Phase 3 first or the new page first: the new page's sidebar and rows show "In library" and "Can't play: encrypted", which Phase 3 provides. Suggested: build the music-library page now with download states as they are, then Phase 3 fills in the library states.

## Chart quality (Crono141, 2026-12-19)

Crono141 asked for a way to pick the best of several charts of one song. Rhythmverse has no chart rating; thanks and downloads are the signals (docs/RHYTHMVERSE.md, "Chart quality"). Rows show the thanks count after the album. The sidebar's source row shows the quality line ("15 Thanks · 345 Downloads · All Difficulties · Multitrack · 3 Other Charts of This Song"), because the origin is nearly always "Custom/Unknown" there and the library's info rows leave no room for another. Charts of the same song are listed best first. Most Downloaded remains the only quality sort over the whole catalog: the server can't sort by thanks.

**Most Thanked (0.4.3, searches only):** offered in Sort By only while a search is active, because the browser has to sort the loaded result itself. Searches ask for 100 results per request (the source's maximum), so most results arrive whole; a larger one ("Iron Maiden": 253 files) loads the rest as the player scrolls, re-sorted as it arrives. The server is asked for Most Downloaded meanwhile. Clearing the search switches back to Most Downloaded. Sections: 100+, 50+, 10+, 1-9 Thanks, No Thanks Yet.

**Stats column (0.4.4, Crono141, 2026-12-20):** the quality line in the sidebar's source row overflowed (that row's text box grows with its text instead of wrapping). Thanks and downloads moved to a column at the right of each song row: YARG's own filled favorite heart (from `SongView._favouriteFilled`) for thanks, since YARG's font has no thumbs-up glyph, and a download arrow drawn by the plugin, each with its count (12.3K above 10,000). The column is added to each of YARG's pooled `SongView` rows and refreshed when a row shows another item (`src/UI/Library/StatsColumn.cs`). The source row shows the origin again. "All Difficulties", "Multitrack" and the other-charts count are no longer shown anywhere.

**Song previews (0.5.0, Crono141, 2026-12-20):** Crono141 asked for audio previews; YouTube was ruled out (getting audio out of it breaks its terms and breaks often), as were "watch chart video" and "search YouTube" links (too clunky). Previews are Deezer's official 30-second clips: resting on a song for 0.9 s looks it up by artist and title, and the clip fades in, loops and fades out like the music library's own preview, at YARG's Preview Volume. Songs Deezer doesn't have (or only has as karaoke, tribute or 8-bit versions) stay silent. On by default; More Options has "Song Previews: On/Off", the config `[Previews] Enabled`. Details: docs/PREVIEWS.md.

**Songs you already have (0.5.2, Crono141, 2026-12-20):** the browser reads YARG's whole library (`SongContainer.Songs`, every song folder) and matches by artist and title, ignoring case, accents, punctuation and bracketed parts (`src/Browse/LibraryIndex.cs`). Same title and charter: the row says "In Library" and the button is disabled. Same song, other charter or version (for example "(2x Bass Pedal)"): "Other Chart in Library", still downloadable. More Options has "Hide Songs in My Library" (config `[Browse] HideSongsInLibrary`), which leaves out both kinds; the header counts them. The library is read again whenever YARG replaces its song list (a rescan): the names are taken on the main thread and the index is built on the thread pool.

**Mouse on the sort bar (0.5.3, Crono141, 2026-12-20):** clicking "SORTED BY ..." opens Sort By and clicking the parts label opens the parts selector (TextMeshPro link tags in the bar's one text, read by `HeaderLinks`); the up/down arrows on the left reverse the order. Sort By also has "Reverse Order (now Z-A)" for controllers. Reversed, the bar shows the direction ("SORTED BY ARTIST  Z-A"); config `[Browse] Reverse`.


**Library screen (1.6.0, Crono141, 2026-12-21):** the Downloads screen below became the Library screen (`SongBrowserMenu.Library.cs`): one list at a time, picked with Blue (In Progress, Failed, All Songs, Downloaded, Duplicates, No Video, Hidden, Removed; each with its count), the search box searching the list, Left/Right jumping sections (artist letters, months, duplicate sets). Rows are `LibraryRowType` (any list), still title and artist with the status, filmstrip and store in the right column. Green opens the song's actions in a popup, and so does the sidebar button ("Song Actions"; Crono141 wanted one place for everything rather than a button that changes with the song). Play comes first: as the music library's `SongViewType.PrimaryButtonClick`, not practice, no replay, `GlobalVariables.State.SetPlaybackSong`, then `MenuManager.Menu.DifficultySelect` (`YargProbe.Play`; hook feature `PlaySong`), Yellow the video action, Orange the list's options, Red clears the search then goes back. The help bar's "Video" and "Change List" labels go through `YargLabels`. Design and file handling: docs/LIBRARY.md, "The Library screen".

**Downloads screen (1.5.0, Crono141, 2026-12-21):** a second mode of the same page (More Options → Downloads, or a download toast's click; Red goes back). Rows are built by `DownloadsList.Build` (`src/Downloads/DownloadsList.cs`): In Progress (this session's unfinished queue items), Failed or Cancelled (this session's, plus `download-history.json`, so they can be retried after a restart; a song that later downloads drops off), and Downloaded (every `song-browser.json` in the download folder, newest first). Crono141 asked to keep the rows lean and put the detail in the sidebar: a row is title and artist (`DownloadRowType`), with the status, a filmstrip glyph when the song has a video (drawn in code by `StatsColumn.DrawFilmstrip`) and the store's icon in the right-hand column. The sidebar shows the song as the browser does, with the date, the status and its reason, the video and the folder where the difficulty rings would be (`SidebarView.ShowDetails`), and its button is the row's action: Retry Download, Open Download Link, or Find Video. Yellow finds the selected song's video, Blue cancels a download still queued or downloading. The help bar's "Find Video" label is added to YARG's translation table under `SongBrowser.*` (`YargLabels`; hook feature `Labels`), since YARG shows an unknown key as its name and logs a warning. Install records since 1.5.0 also keep the album, album art link, genre, year, length, YARG source and whether a .sng came with its video, for this sidebar.
