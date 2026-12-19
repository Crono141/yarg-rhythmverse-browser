using System;
using System.IO;
using System.Linq;
using Xunit;
using YargSongBrowser.Sources;
using YargSongBrowser.Sources.Rhythmverse;

namespace YargSongBrowser.Tests
{
    public class ParserTests
    {
        internal static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", name));

        private static SongPage Search() => RhythmverseParser.ParseSongPage(Fixture("search-iron-maiden-drums.synthetic.json"), 1, 25);

        [Fact]
        public void Reads_the_counts_and_skips_rows_without_a_file_id()
        {
            var page = Search();
            Assert.Equal(61234, page.TotalAvailable);
            Assert.Equal(57, page.TotalFiltered); // sent as a string
            Assert.Equal(4, page.Returned);
            Assert.Equal(3, page.Songs.Count);
            Assert.True(page.HasMore);
        }

        [Fact]
        public void Maps_a_typed_record()
        {
            var song = Search().Songs[0];
            Assert.Equal("0123456789abcdef0123456789abcdef", song.FileId);
            Assert.Equal("rhythmverse", song.Source);
            Assert.True(song.IsCon);
            Assert.Equal("Iron Maiden", song.Artist);
            Assert.Equal("The Trooper", song.Title);
            Assert.Equal("Piece of Mind", song.Album);
            Assert.Equal(1983, song.Year);
            Assert.Equal(252, song.SongLengthSeconds);
            Assert.Equal("Harmonix", song.Charter);
            Assert.Equal("rbuploader", song.Uploader);
            Assert.Equal("rb3xbox", song.GameFormat);
            Assert.Equal(31457280, song.SizeBytes);
            Assert.Equal(9876, song.Downloads);
            Assert.Equal("https://rhythmverse.co/img/albumart/aaa111.jpg", song.AlbumArtUrl);
            Assert.Equal("https://rhythmverse.co/download_file/0123456789abcdef0123456789abcdef", song.DownloadUrl);
            Assert.Equal("https://rhythmverse.co/songfile/0123456789abcdef0123456789abcdef", song.DetailUrl);
            Assert.Equal("https://rhythmverse.co/download/0123456789abcdef0123456789abcdef", song.DownloadPageUrl);
            Assert.Equal("2024-02-03 04:05:06", song.FileUpdated);
            Assert.Equal("bb22", song.GameFileHash);
            Assert.Equal("aa11", song.GameplayFileHash);
            Assert.False(song.IsExternal);
        }

        [Fact]
        public void Difficulties_come_from_the_file_not_the_song()
        {
            var song = Search().Songs[0];
            Assert.Equal(6, song.Difficulty("drums"));
            Assert.Equal(-1, song.Difficulty("vocals")); // the song says 5; this file has no vocals
            Assert.Equal(5, song.Difficulty("guitar"));
            Assert.Null(song.Difficulty("keys"));
        }

        [Fact]
        public void Coerces_numbers_sent_as_text_and_reads_an_author_string()
        {
            var song = Search().Songs[1];
            Assert.Equal(118001, song.SongId);
            Assert.Equal(1984, song.Year);
            Assert.Equal(271, song.SongLengthSeconds); // "271.6", truncated
            Assert.Equal(8650752, song.SizeBytes);
            Assert.Equal(1200, song.Downloads);
            Assert.Equal("yaniv297", song.Charter); // empty charter falls back to the author
            Assert.Equal(6, song.Difficulty("guitar"));
            Assert.Null(song.Difficulty("bass"));   // null is not a difficulty
            Assert.Equal("https://rhythmverse.co/img/albumart/bbb222.png", song.AlbumArtUrl);
        }

        [Fact]
        public void Skips_placeholder_dates()
        {
            var song = Search().Songs[1];
            Assert.Equal("2026-11-30 21:15:00", song.Uploaded);
            Assert.Equal("", song.FileUpdated);
        }

        [Fact]
        public void Flags_externally_hosted_files_and_fills_in_missing_parts()
        {
            var song = Search().Songs[2];
            Assert.True(song.IsExternal);
            Assert.Equal("https://drive.google.com/drive/folders/XYZ", song.ExternalUrl);
            Assert.Equal("", song.AlbumArtUrl);
            Assert.Equal("", song.DownloadUrl);
            Assert.Equal("https://rhythmverse.co/songfile/00000000000000000000000000000abc", song.DetailUrl);
            Assert.Null(song.Year);
        }

        [Fact]
        public void No_results_is_an_empty_page_not_an_error()
        {
            var page = RhythmverseParser.ParseSongPage(Fixture("no-results.synthetic.json"), 1, 25);
            Assert.Empty(page.Songs);
            Assert.Equal(0, page.TotalFiltered);
            Assert.False(page.HasMore);
        }

        [Fact]
        public void An_error_status_becomes_an_exception_with_the_message()
        {
            var e = Assert.Throws<SourceException>(() => RhythmverseParser.ParseSongPage(Fixture("error.synthetic.json"), 1, 25));
            Assert.Contains("Too many requests", e.Message);
        }

        [Fact]
        public void An_html_page_becomes_a_clear_exception()
        {
            var e = Assert.Throws<SourceException>(() => RhythmverseParser.ParseSongPage(Fixture("html.synthetic.html"), 1, 25));
            Assert.Contains("web page", e.Message);
        }

        [Fact]
        public void Broken_json_becomes_an_exception()
        {
            Assert.Throws<SourceException>(() => RhythmverseParser.ParseSongPage("{ \"status\": ", 1, 25));
            Assert.Throws<SourceException>(() => RhythmverseParser.ParseSongPage("", 1, 25));
        }

        [Fact]
        public void The_dictionary_data_comes_back_as_is()
        {
            var data = RhythmverseParser.ParseData(Fixture("dictionary.synthetic.json"));
            Assert.Equal("Drums", (string) data["instrument"]["drums"]);
        }
    }
}
