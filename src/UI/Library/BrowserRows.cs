using System;
using UnityEngine;
using YARG.Helpers;
using YARG.Menu.Data;
using YARG.Menu.MusicLibrary;
using YARG.Song;
using YargSongBrowser.Browse;
using YargSongBrowser.Sources;

namespace YargSongBrowser.UI.Library
{
    /// <summary>
    /// One song from a source, drawn by YARG's own <c>SongView</c> row: title and artist in the library's colors, the
    /// origin's source icon on the left, and the download state after the artist (45%, In Library...).
    /// </summary>
    internal sealed class SongRowType : ViewType
    {
        public readonly SongFile Song;
        private readonly SongBrowserMenu _menu;

        public SongRowType(SongBrowserMenu menu, SongFile song)
        {
            _menu = menu;
            Song = song;
        }

        public override BackgroundType Background => BackgroundType.Normal;
        public override string StableId => "Browse:" + Song.Key;

        public override string GetPrimaryText(bool selected) => FormatAs(SongRow.Escape(Song.Title), TextType.Primary, selected);

        public override string GetSecondaryText(bool selected)
        {
            string artist = FormatAs(SongRow.Escape(Song.Artist), TextType.Secondary, selected);
            if (Song.Album.Length > 0)
                artist += $"<size=75%><alpha=#99>  {SongRow.Escape(Song.Album)}</size><alpha=#FF>";
            string status = _menu.RowStatus(Song);
            return status.Length == 0 ? artist : artist + "   " + status;
        }

        public override Sprite GetIcon() => Icons.Source(Song.Origin);

        public override void PrimaryButtonClick() => _menu.OnRowClicked(this);
    }

    /// <summary>
    /// A section header (A, B, C..., a year, a length band) in the library's category style, or, in a search, a store's
    /// header above its songs ("RHYTHMVERSE · 253 SONGS"), bigger and in capitals. Not selectable.
    /// </summary>
    internal sealed class SectionRowType : ViewType
    {
        public readonly string Text;
        public readonly bool Store;

        public SectionRowType(string text, bool store = false)
        {
            Text = text;
            Store = store;
        }

        public override BackgroundType Background => BackgroundType.Category;
        public override bool IsSelectable => false;
        public override bool UseWiderPrimaryText => true;
        public override string StableId => (Store ? "BrowseStore:" : "BrowseSection:") + Text;

        public override string GetPrimaryText(bool selected) => Store
            ? TextColorer.StyleString(SongRow.Escape(Text.ToUpperInvariant()), MenuData.Colors.HeaderSecondary, 700)
            : TextColorer.StyleString(SongRow.Escape(Text), MenuData.Colors.HeaderPrimary, 550);
    }

    /// <summary>
    /// The last row of a store's list: "More songs..." (selecting it loads that store's next page), "Loading...", an
    /// error to retry, or the end.
    /// </summary>
    internal sealed class MoreRowType : ViewType
    {
        private readonly SongBrowserMenu _menu;
        public readonly BrowseResults Results;

        public MoreRowType(SongBrowserMenu menu, BrowseResults results)
        {
            _menu = menu;
            Results = results;
        }

        public override BackgroundType Background => BackgroundType.Button;
        public override string StableId => "BrowseMore:" + Results.Source?.Id;

        public override string GetPrimaryText(bool selected) => FormatAs(_menu.MoreRowText(Results), TextType.Bright, selected);

        public override void PrimaryButtonClick() => _menu.OnMoreClicked(Results);
    }

    internal static class Icons
    {
        /// <summary>YARG's icon for a source id ("rb3", "gh3"...), or its default (custom) icon; null if YARG has none.</summary>
        public static Sprite Source(string origin)
        {
            try
            {
                return SongSources.SourceToIcon(string.IsNullOrEmpty(origin) ? "custom" : origin);
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static string SourceName(string origin)
        {
            try
            {
                return SongSources.SourceToGameName(string.IsNullOrEmpty(origin) ? "custom" : origin);
            }
            catch (Exception)
            {
                return origin;
            }
        }
    }
}
