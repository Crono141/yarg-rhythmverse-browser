using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Browse
{
    /// <summary>
    /// What the page lists, across stores (Crono141, 2026-12-20): browsing shows one store, the one the player picked;
    /// a search asks every store and shows their songs in one list, sorted together, each row marked with its store's
    /// icon. Each store keeps its own <see cref="BrowseResults"/> (its pages, its errors); "more" asks every store that
    /// has more for its next page, one request per store. No Unity here.
    ///
    /// A sort by a count one store doesn't keep (Chorus Encore has no downloads or thanks) can't place that store's
    /// songs among the others, so they're dealt in between, in that store's own order: one after each counted song.
    /// </summary>
    public sealed class StoreResults
    {
        private readonly Dictionary<string, BrowseResults> _lists = new Dictionary<string, BrowseResults>(StringComparer.Ordinal);
        private Func<SongFile, bool> _exclude;
        private bool _hideCons;
        private int _number;
        private IReadOnlyList<SongFile> _visible = Array.Empty<SongFile>();
        private int _visibleVersion = -1;

        /// <summary>The stores' lists in use, in store order: one when browsing, every store when searching.</summary>
        public IReadOnlyList<BrowseResults> Active { get; private set; } = Array.Empty<BrowseResults>();

        /// <summary>Goes up with each new search or browse, so the page can tell a new list from a longer one.</summary>
        public int SearchNumber => _number;

        public bool Started => Active.Count > 0;
        public bool Searching { get; private set; }

        /// <summary>The query of the first store's list: the sort and direction the list is shown in.</summary>
        public SearchQuery Query => Active.Count > 0 ? Active[0].Query : null;

        /// <summary>The list for a store, made on first use.</summary>
        public BrowseResults For(ISongSource source)
        {
            if (!_lists.TryGetValue(source.Id, out var list))
            {
                list = new BrowseResults { HideCons = _hideCons, Exclude = _exclude };
                _lists[source.Id] = list;
            }
            return list;
        }

        /// <summary>
        /// Starts a new list: <paramref name="browse"/> alone when the text is empty, else every store in
        /// <paramref name="all"/>, each with the query <paramref name="queryFor"/> makes for it (page sizes and sorts differ).
        /// </summary>
        /// <returns>Done when every store has answered its first page.</returns>
        public Task Start(string text, ISongSource browse, IEnumerable<ISongSource> all, Func<ISongSource, SearchQuery> queryFor)
        {
            Searching = !string.IsNullOrWhiteSpace(text);
            var sources = Searching ? all.ToList() : new List<ISongSource> { browse };
            _number++;
            Active = sources.Select(For).ToList();
            var started = new List<Task>();
            for (int i = 0; i < sources.Count; i++) started.Add(Active[i].SearchAsync(sources[i], queryFor(sources[i])));
            return Task.WhenAll(started);
        }

        /// <summary>Changes whenever anything shown changes.</summary>
        public int Version => Active.Sum(l => l.Version) + _number * 7919;

        /// <summary>The rows to show: every store's songs in one order.</summary>
        public IReadOnlyList<SongFile> Visible
        {
            get
            {
                int version = Version;
                if (version != _visibleVersion)
                {
                    _visible = Merge(Active.Select(l => l.Visible).ToList(), Query?.Sort ?? SongSort.Newest, Query?.IsDescending ?? true);
                    _visibleVersion = version;
                }
                return _visible;
            }
        }

        /// <summary>
        /// Every store's (already sorted) songs in one order. Stores whose songs all lack the sort's value (counts the
        /// store doesn't keep) are dealt in between the others' songs, one after each, in their own order.
        /// </summary>
        public static IReadOnlyList<SongFile> Merge(IReadOnlyList<IReadOnlyList<SongFile>> lists, SongSort sort, bool descending)
        {
            var nonEmpty = lists.Where(l => l.Count > 0).ToList();
            if (nonEmpty.Count == 0) return Array.Empty<SongFile>();
            if (nonEmpty.Count == 1) return nonEmpty[0];

            var ranked = nonEmpty.Where(l => !l.All(s => SongOrder.Missing(s, sort))).ToList();
            var unranked = nonEmpty.Where(l => l.All(s => SongOrder.Missing(s, sort))).ToList();
            if (ranked.Count == 0)
            {
                ranked = new List<IReadOnlyList<SongFile>> { unranked[0] };
                unranked.RemoveAt(0);
            }

            // Ranked stores: one stable sort over all of them (each is sorted already; ties keep store order).
            var order = SongOrder.For(sort, descending);
            var all = ranked.SelectMany((list, store) => list.Select((song, index) => (song, store, index))).ToList();
            all.Sort((a, b) =>
            {
                int c = order.Compare(a.song, b.song);
                if (c != 0) return c;
                c = a.store.CompareTo(b.store);
                return c != 0 ? c : a.index.CompareTo(b.index);
            });
            if (unranked.Count == 0) return all.Select(x => x.song).ToList();

            var merged = new List<SongFile>(all.Count + unranked.Sum(l => l.Count));
            int next = 0;
            foreach (var (song, _, _) in all)
            {
                merged.Add(song);
                foreach (var list in unranked)
                    if (next < list.Count) merged.Add(list[next]);
                next++;
            }
            for (; unranked.Any(l => next < l.Count); next++)
                foreach (var list in unranked)
                    if (next < list.Count) merged.Add(list[next]);
            return merged;
        }

        public long TotalFiltered => Active.Sum(l => l.TotalFiltered);
        public int HiddenCount => Active.Sum(l => l.HiddenCount);
        public int StoreOnlyCount => Active.Sum(l => l.StoreOnlyCount);
        public int ExcludedCount => Active.Sum(l => l.ExcludedCount);

        public bool Loading => Active.Any(l => l.Loading);
        /// <summary>A store has more to load (and isn't failing).</summary>
        public bool HasMore => Active.Any(l => l.HasMore && l.Error == null);

        /// <summary>Why a store's last request failed, named when several stores are listed; null if none failed.</summary>
        public string Error
        {
            get
            {
                var failed = Active.FirstOrDefault(l => l.Error != null);
                if (failed == null) return null;
                return Active.Count > 1 ? $"{failed.Source?.Name}: {failed.Error}" : failed.Error;
            }
        }

        /// <summary>The next page from every store that has more, one request each.</summary>
        public Task LoadMoreAsync() =>
            Task.WhenAll(Active.Where(l => l.HasMore && !l.Loading && l.Error == null).Select(l => l.LoadMoreAsync()));

        /// <summary>Tries every failed store's last request again.</summary>
        public Task RetryAsync() => Task.WhenAll(Active.Where(l => l.Error != null).Select(l => l.RetryAsync()));

        public bool HideCons
        {
            get => _hideCons;
            set
            {
                _hideCons = value;
                foreach (var list in _lists.Values) list.HideCons = value;
            }
        }

        public Func<SongFile, bool> Exclude
        {
            get => _exclude;
            set
            {
                _exclude = value;
                foreach (var list in _lists.Values) list.Exclude = value;
            }
        }

        public void Refilter()
        {
            foreach (var list in Active) list.Refilter();
        }
    }
}
