using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Browse
{
    /// <summary>
    /// What the page lists, across stores (Crono141, 2026-12-20): browsing shows one store, the one the player picked; a
    /// search asks every store and shows one section per store, each loading its next page on its own as the player
    /// scrolls through it. Each store's list is a <see cref="BrowseResults"/>, kept for the session. No Unity here.
    /// </summary>
    public sealed class StoreResults
    {
        private readonly Dictionary<string, BrowseResults> _lists = new Dictionary<string, BrowseResults>(StringComparer.Ordinal);
        private Func<SongFile, bool> _exclude;
        private bool _hideCons;
        private int _number;

        /// <summary>The lists shown, in store order: one when browsing, every store when searching.</summary>
        public IReadOnlyList<BrowseResults> Active { get; private set; } = Array.Empty<BrowseResults>();

        /// <summary>Goes up with each new search or browse, so the page can tell a new list from a longer one.</summary>
        public int SearchNumber => _number;

        public bool Started => Active.Count > 0;
        public bool Searching { get; private set; }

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

        public long TotalFiltered => Active.Sum(l => l.TotalFiltered);
        public int HiddenCount => Active.Sum(l => l.HiddenCount);
        public int StoreOnlyCount => Active.Sum(l => l.StoreOnlyCount);
        public int ExcludedCount => Active.Sum(l => l.ExcludedCount);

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
