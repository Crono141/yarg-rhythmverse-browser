using System;
using UnityEngine;
using YARG.Helpers;
using YARG.Menu.Data;
using YARG.Menu.MusicLibrary;
using YARG.Song;
using YargSongBrowser.Browse;
using YargSongBrowser.Downloads;
using YargSongBrowser.Game;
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

    /// <summary>A section header (A, B, C..., a year, a length band) in the library's category style. Not selectable.</summary>
    internal sealed class SectionRowType : ViewType
    {
        public readonly string Text;

        public SectionRowType(string text) { Text = text; }

        public override BackgroundType Background => BackgroundType.Category;
        public override bool IsSelectable => false;
        public override bool UseWiderPrimaryText => true;
        public override string StableId => "BrowseSection:" + Text;

        public override string GetPrimaryText(bool selected) =>
            TextColorer.StyleString(SongRow.Escape(Text), MenuData.Colors.HeaderPrimary, 550);
    }

    /// <summary>
    /// The last row: "More songs..." (selecting it loads the next page from each store with more), "Loading...", an
    /// error to retry, or the end.
    /// </summary>
    internal sealed class MoreRowType : ViewType
    {
        private readonly SongBrowserMenu _menu;

        public MoreRowType(SongBrowserMenu menu) { _menu = menu; }

        public override BackgroundType Background => BackgroundType.Button;
        public override string StableId => "BrowseMore";

        public override string GetPrimaryText(bool selected) => FormatAs(_menu.MoreRowText(), TextType.Bright, selected);

        public override void PrimaryButtonClick() => _menu.OnMoreClicked();
    }

    /// <summary>
    /// One song on the Downloads screen: title and artist like a library row; the status, a filmstrip when the song has
    /// a video, and the store's icon on the right (<see cref="StatsColumn"/>); everything else in the sidebar.
    /// </summary>
    internal sealed class DownloadRowType : ViewType
    {
        private readonly SongBrowserMenu _menu;
        public DownloadEntry Entry { get; private set; }
        /// <summary>The status as shown; the column redraws when it changes.</summary>
        public string Status { get; private set; } = "";
        public int Tone { get; private set; }
        public bool HasVideo { get; private set; }

        public DownloadRowType(SongBrowserMenu menu, DownloadEntry entry)
        {
            _menu = menu;
            Update(entry);
        }

        /// <summary>Takes a newer reading of the same download; checks the folder for a video only when its status changed.</summary>
        public void Update(DownloadEntry entry)
        {
            bool cantPlay = entry.Folder != null && DownloadLibrary.CantPlayReason(entry.Folder) != null;
            string status = DownloadsList.Status(entry, cantPlay);
            if (entry.Section == DownloadsSection.Downloaded && entry.Folder != null && BrowserServices.Instance.Videos?.IsQueued(entry.Folder) == true)
                status = "Finding Video";
            bool changed = status != Status || Entry == null;
            Entry = entry;
            Tone = DownloadsList.Tone(entry, cantPlay);
            Status = status;
            if (changed) HasVideo = entry.Section == DownloadsSection.Downloaded && DownloadsList.HasVideo(entry);
        }

        public override BackgroundType Background => BackgroundType.Normal;
        public override string StableId => "Download:" + Entry.Key;

        public override string GetPrimaryText(bool selected) =>
            FormatAs(SongRow.Escape(Entry.Song.Title.Length > 0 ? Entry.Song.Title : "(untitled)"), TextType.Primary, selected);

        public override string GetSecondaryText(bool selected)
        {
            string artist = FormatAs(SongRow.Escape(Entry.Song.Artist), TextType.Secondary, selected);
            if (Entry.Song.Album.Length > 0)
                artist += $"<size=75%><alpha=#99>  {SongRow.Escape(Entry.Song.Album)}</size><alpha=#FF>";
            return artist;
        }

        public override Sprite GetIcon() => Icons.Source(Entry.Song.Origin);

        public override void PrimaryButtonClick() => _menu.OnDownloadRowClicked(this);
    }

    /// <summary>A line of text in the list (the Downloads screen when it's empty). Selectable so the list has a row.</summary>
    internal sealed class NoteRowType : ViewType
    {
        private readonly string _text;

        public NoteRowType(string text) { _text = text; }

        public override BackgroundType Background => BackgroundType.Button;
        public override string StableId => "Note:" + _text;

        public override string GetPrimaryText(bool selected) => FormatAs(SongRow.Escape(_text), TextType.Bright, selected);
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
