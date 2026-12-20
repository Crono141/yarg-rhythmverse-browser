using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Browse
{
    /// <summary>
    /// The Song Browser's result list, without Unity: the current search, the pages loaded so far, and what to show.
    ///
    /// Everything loaded is kept sorted here by what the player sees (<see cref="SongOrder"/>). The source's own sort
    /// only decides which songs arrive next: Rhythmverse sorts by the file's fields, which can be empty or differ from
    /// the song's (files with no <c>file_artist</c> come first when sorting by artist), and its search barely sorts at
    /// all. A song that arrives out of place joins its right section. Among songs that sort the same, formats YARG
    /// can always play come before Rock Band CONs (whose audio may be encrypted); CONs can also be hidden.
    ///
    /// Only one request runs at a time: a new search cancels the one before, and a late answer to an old search is
    /// dropped.
    /// </summary>
    public sealed class BrowseResults
    {
        private readonly List<SongFile> _loaded = new List<SongFile>();
        private readonly HashSet<string> _keys = new HashSet<string>(StringComparer.Ordinal);
        private CancellationTokenSource _cancel;
        /// <summary>The last song of the newest page, in the source's own order: how far its paging has got.</summary>
        private SongFile _frontier;
        private int _generation;
        private bool _hideCons;

        public SearchQuery Query { get; private set; }
        /// <summary>Goes up with each new search (not with each page), so the UI can tell a new list from a longer one.</summary>
        public int SearchNumber => _generation;
        public ISongSource Source { get; private set; }

        /// <summary>The rows to show, in order.</summary>
        public IReadOnlyList<SongFile> Visible { get; private set; } = Array.Empty<SongFile>();

        public bool Loading { get; private set; }
        /// <summary>Why the last request failed, for the player; null if it didn't.</summary>
        public string Error { get; private set; }
        public long TotalFiltered { get; private set; }
        public bool HasMore { get; private set; }
        /// <summary>How many loaded rows <see cref="HideCons"/> is hiding.</summary>
        public int HiddenCount { get; private set; }
        /// <summary>
        /// Songs to leave out, such as those already in the player's library; null for none. Call <see cref="Refilter"/>
        /// after changing it or what it depends on.
        /// </summary>
        public Func<SongFile, bool> Exclude { get; set; }

        /// <summary>How many loaded rows are official store-only DLC (always left out).</summary>
        public int StoreOnlyCount { get; private set; }

        /// <summary>How many loaded rows <see cref="Exclude"/> is leaving out.</summary>
        public int ExcludedCount { get; private set; }

        /// <summary>Applies <see cref="Exclude"/> and <see cref="HideCons"/> again to what's loaded.</summary>
        public void Refilter() => Rebuild();

        /// <summary>Loaded songs waiting for the source's paging to reach their place (see <see cref="Rebuild"/>).</summary>
        public int HeldBack { get; private set; }

        /// <summary>
        /// Holding back applies while browsing with more to load. A search is loaded whole (the source barely sorts
        /// it anyway), and once the last page is in, every song has its place.
        /// </summary>
        private bool HoldsBack => Query != null && Query.Text.Length == 0 && HasMore;
        /// <summary>Changes whenever anything shown changes, so the UI knows when to redraw.</summary>
        public int Version { get; private set; }
        /// <summary>True once the first page of the current search has come back (or failed).</summary>
        public bool Started => Query != null;

        public bool HideCons
        {
            get => _hideCons;
            set
            {
                if (_hideCons == value) return;
                _hideCons = value;
                Rebuild();
            }
        }

        /// <summary>Starts a new search from page 1, cancelling any request still running.</summary>
        public Task SearchAsync(ISongSource source, SearchQuery query)
        {
            _cancel?.Cancel();
            _cancel = new CancellationTokenSource();
            int generation = ++_generation;
            Source = source;
            Query = Copy(query, 1);
            _loaded.Clear();
            _keys.Clear();
            _frontier = null;
            TotalFiltered = 0;
            HasMore = false;
            Error = null;
            Rebuild();
            return LoadAsync(Query, generation, _cancel.Token);
        }

        /// <summary>Loads the next page of the current search, if there is one and nothing is loading.</summary>
        public Task LoadMoreAsync()
        {
            if (Query == null || Loading || !HasMore || Error != null) return Task.CompletedTask;
            var next = Copy(Query, Query.Page + 1);
            Query = next;
            return LoadAsync(next, _generation, _cancel.Token);
        }

        /// <summary>Tries the last request again after an error.</summary>
        public Task RetryAsync()
        {
            if (Query == null || Loading || Error == null) return Task.CompletedTask;
            Error = null;
            return LoadAsync(Query, _generation, _cancel.Token);
        }

        private async Task LoadAsync(SearchQuery query, int generation, CancellationToken cancel)
        {
            Loading = true;
            Version++;
            SongPage page = null;
            string error = null;
            try
            {
                // Off the caller's thread: parsing a page is work the game's main thread shouldn't do.
                page = await Task.Run(() => Source.SearchAsync(query, cancel), cancel);
            }
            catch (OperationCanceledException)
            {
                return; // a newer search took over; it owns Loading now
            }
            catch (SourceException e)
            {
                error = e.Message;
            }
            catch (Exception e)
            {
                error = "Something went wrong: " + e.Message;
            }

            if (generation != _generation) return;
            Loading = false;
            if (error != null)
            {
                Error = error; // Query still names the failed page, so Retry asks for it again
                Version++;
                return;
            }

            TotalFiltered = page.TotalFiltered;
            // A store may leave charts out of a page (Encore without a chosen part): paging goes on while it returned any.
            HasMore = page.HasMore && Math.Max(page.Returned, page.Songs.Count) > 0;
            foreach (var song in page.Songs)
                if (_keys.Add(song.Key)) _loaded.Add(song);
            if (page.Songs.Count > 0) _frontier = page.Songs[page.Songs.Count - 1];
            Rebuild();
        }

        private void Rebuild()
        {
            var order = SongOrder.For(Query?.Sort ?? SongSort.Newest, Query?.IsDescending ?? true);
            // _loaded keeps arrival order, so a stable sort (index as the last tie-break) never shuffles equal rows.
            var sorted = _loaded.Select((song, index) => (song, index)).ToList();
            sorted.Sort((a, b) =>
            {
                int c = order.Compare(a.song, b.song);
                return c != 0 ? c : a.index.CompareTo(b.index);
            });
            var all = sorted.Select(x => x.song);

            // While browsing, the source's paging only reaches so far; a song that sorts past that point arrived out of
            // order (Rhythmverse lists files without their own artist field first) and waits until the pages get to
            // its place. Otherwise each new page would land above it, above where the player is reading.
            HeldBack = 0;
            if (HoldsBack && _frontier != null)
            {
                var sort = Query.Sort;
                bool descending = Query.IsDescending;
                var reached = all.Where(s => SongOrder.ComparePrimary(s, _frontier, sort, descending) <= 0).ToList();
                HeldBack = _loaded.Count - reached.Count;
                all = reached;
            }

            // Official store-only DLC has nothing to download: always left out, only counted.
            var available = all.Where(s => !s.StoreOnly).ToList();
            StoreOnlyCount = all.Count() - available.Count;
            var shown = available;
            var exclude = Exclude;
            var kept = exclude != null ? shown.Where(s => !exclude(s)).ToList() : shown;
            ExcludedCount = shown.Count - kept.Count;
            var visible = _hideCons ? kept.Where(s => s.IsCon != true).ToList() : kept;
            HiddenCount = kept.Count - visible.Count;
            Visible = visible;
            Version++;
        }

        private static SearchQuery Copy(SearchQuery query, int page)
        {
            var copy = new SearchQuery { Text = query.Text ?? "", Page = page, Records = query.Records, Sort = query.Sort, Descending = query.Descending };
            foreach (var pair in query.Filters) copy.Filters[pair.Key] = new List<string>(pair.Value);
            return copy;
        }
    }
}
