using System;
using System.Collections.Generic;
using System.Linq;
using YargSongBrowser.Sources;

namespace YargSongBrowser.Browse
{
    /// <summary>
    /// Which parts a song must have charted. Several instruments mean all of them (checked live on Rhythmverse,
    /// 2026-12-19: <c>instrument[]=guitar&amp;instrument[]=bass&amp;...</c> only returns files with every one).
    /// </summary>
    public sealed class PartsChoice
    {
        /// <summary>Stored in the plugin's config.</summary>
        public readonly string Id;
        public readonly string Label;
        /// <summary>Instrument filter codes (Rhythmverse's for now); empty for any song.</summary>
        public readonly string[] Instruments;

        public PartsChoice(string id, string label, params string[] instruments)
        {
            Id = id;
            Label = label;
            Instruments = instruments;
        }

        /// <summary>The one instrument whose difficulty rows show, or null when several or none are chosen.</summary>
        public string Single => Instruments.Length == 1 ? Instruments[0] : null;

        public bool RequiresKeys => Instruments.Contains("keys");

        public void ApplyTo(SearchQuery query)
        {
            if (Instruments.Length > 0) query.Filter("instrument", Instruments);
            else query.Filters.Remove("instrument");
        }
    }

    /// <summary>The browser's filter and sort choices, without Unity.</summary>
    public static class BrowseOptions
    {
        public const string FullBandId = "fullband";
        public const string FullBandKeysId = "fullband+keys";

        /// <summary>Full band first: Crono141's default (2026-12-19), with a one-button switch to also require keys.</summary>
        public static readonly IReadOnlyList<PartsChoice> Parts = new[]
        {
            new PartsChoice(FullBandId, "Full Band", "guitar", "bass", "drums", "vocals"),
            new PartsChoice(FullBandKeysId, "Full Band + Keys", "guitar", "bass", "drums", "vocals", "keys"),
            new PartsChoice("any", "Any"),
            new PartsChoice("guitar", "Guitar", "guitar"),
            new PartsChoice("bass", "Bass", "bass"),
            new PartsChoice("drums", "Drums", "drums"),
            new PartsChoice("vocals", "Vocals", "vocals"),
            new PartsChoice("keys", "Keys", "keys"),
        };

        public static PartsChoice FindParts(string id) => Parts.FirstOrDefault(p => p.Id == id) ?? Parts[0];

        public static int PartsIndex(string id)
        {
            for (int i = 0; i < Parts.Count; i++)
                if (Parts[i].Id == id) return i;
            return 0;
        }

        /// <summary>The quick keys switch: Full Band and Full Band + Keys swap; any other choice goes to Full Band + Keys.</summary>
        public static string ToggleKeys(string id) => id == FullBandKeysId ? FullBandId : FullBandKeysId;

        /// <summary>
        /// The sorts, labelled in the music library's own words (YARG's <c>SortAttribute</c> names; Most Downloaded
        /// has no YARG equivalent). All are done by the song source, so paging stays one request at a time.
        /// </summary>
        public static readonly IReadOnlyList<(SongSort Sort, string Label)> Sorts = new[]
        {
            (SongSort.MostDownloaded, "Most Downloaded"),
            (SongSort.Newest, "Date Added"),
            (SongSort.Title, "Song"),
            (SongSort.Artist, "Artist"),
            (SongSort.Charter, "Charter"),
            (SongSort.Length, "Duration"),
            (SongSort.ReleaseDate, "Year"),
        };

        public static int SortIndex(SongSort sort) => Math.Max(0, Sorts.ToList().FindIndex(s => s.Sort == sort));

        /// <summary>A query for the current choices; text shorter than the source's minimum browses instead.</summary>
        public static SearchQuery Query(string text, SongSort sort, string partsId, int records)
        {
            var query = new SearchQuery { Text = (text ?? "").Trim(), Sort = sort, Records = records };
            FindParts(partsId).ApplyTo(query);
            return query;
        }
    }
}
