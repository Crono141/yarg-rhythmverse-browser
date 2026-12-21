using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Xunit;
using YargSongBrowser.Downloads;

namespace YargSongBrowser.Tests
{
    public class ConVideoTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "sb-con-" + Guid.NewGuid().ToString("N"));

        public ConVideoTests() => Directory.CreateDirectory(_root);

        public void Dispose()
        {
            try { Directory.Delete(_root, true); } catch { /* best effort */ }
        }

        // The shape of a custom's songs.dta (C3 format): quoted keys, comments, a nested 'song' list.
        private const string TwoSongDta = @"
; a comment
('wishyouwerehere'
   ('name' ""Wish You Were Here"")
   ('artist' ""Pink Floyd"")
   ('master' 1)
   ('song'
      ('name' ""songs/wishyouwerehere/wishyouwerehere"")
      ('tracks' (('drum' (0 1)) ('bass' 2)))
   )
   ('song_id' 1234)
)
(dontstop
   (name ""Don't Stop Believin'"")
   (artist ""Journey"")
   (song (name ""songs/journey_dsb/journey_dsb"") (cores (-1 -1 1)))
)";

        [Fact]
        public void The_song_list_gives_each_songs_title_artist_and_files()
        {
            var songs = Dta.ReadSongs(Encoding.UTF8.GetBytes(TwoSongDta));

            Assert.Equal(2, songs.Count);
            Assert.Equal(("wishyouwerehere", "Wish You Were Here", "Pink Floyd", "songs/wishyouwerehere/wishyouwerehere", "wishyouwerehere"),
                (songs[0].ShortName, songs[0].Name, songs[0].Artist, songs[0].Location, songs[0].SubName));
            Assert.Equal(("Don't Stop Believin'", "Journey", "journey_dsb"), (songs[1].Name, songs[1].Artist, songs[1].SubName));
            Assert.Equal("Journey - Don't Stop Believin'", songs[1].Display);
        }

        [Fact]
        public void A_latin1_song_list_is_read_too()
        {
            var bytes = Encoding.GetEncoding(28591).GetBytes("(x (name \"Café\") (artist \"Mötley Crüe\") (song (name \"songs/x/x\")))");
            var song = Dta.ReadSongs(bytes).Single();
            Assert.Equal(("Café", "Mötley Crüe"), (song.Name, song.Artist));
        }

        private static byte[] Mogg(int version, byte[] ogg, int headerLength = 16)
        {
            var bytes = new byte[headerLength + ogg.Length];
            BitConverter.GetBytes(version).CopyTo(bytes, 0);
            BitConverter.GetBytes(headerLength).CopyTo(bytes, 4);
            ogg.CopyTo(bytes, headerLength);
            return bytes;
        }

        private static readonly byte[] Ogg = Encoding.ASCII.GetBytes("OggS-pretend-vorbis-audio");

        [Fact]
        public void The_audio_comes_out_of_an_unencrypted_mogg()
        {
            var output = new MemoryStream();
            Assert.Null(Downloads.Mogg.ExtractOgg(new MemoryStream(Mogg(0x0A, Ogg, 32)), output));
            Assert.Equal(Ogg, output.ToArray());
        }

        [Theory]
        [InlineData(0x0B)]
        [InlineData(0x0C)]
        [InlineData(0x0D)]
        [InlineData(0xF0)]
        public void An_encrypted_mogg_is_left_alone(int version)
        {
            var output = new MemoryStream();
            Assert.Equal("its audio is encrypted", Downloads.Mogg.ExtractOgg(new MemoryStream(Mogg(version, Ogg)), output));
            Assert.Equal(0, output.Length);
        }

        [Fact]
        public void A_damaged_mogg_is_refused()
        {
            Assert.Equal("its audio file is damaged", Downloads.Mogg.ExtractOgg(new MemoryStream(new byte[] { 10, 0 }), new MemoryStream()));
            Assert.Equal("its audio isn't Ogg", Downloads.Mogg.ExtractOgg(new MemoryStream(Mogg(0x0A, Encoding.ASCII.GetBytes("RIFF....."))), new MemoryStream()));
        }

        private string OggFile(int channels)
        {
            // An Ogg page header (27 bytes, one segment) holding a Vorbis identification packet.
            var page = new List<byte>(Encoding.ASCII.GetBytes("OggS"));
            page.AddRange(new byte[22]);
            page.Add(1);  // page_segments
            page.Add(30); // segment table
            page.Add(1);
            page.AddRange(Encoding.ASCII.GetBytes("vorbis"));
            page.AddRange(new byte[4]); // version
            page.Add((byte) channels);
            page.AddRange(new byte[19]);
            string path = Path.Combine(_root, "audio-" + channels + ".ogg");
            File.WriteAllBytes(path, page.ToArray());
            return path;
        }

        [Fact]
        public void The_channel_count_comes_from_the_vorbis_header()
        {
            Assert.Equal(14, Vorbis.Channels(OggFile(14)));
            Assert.Equal(2, Vorbis.Channels(OggFile(2)));
            File.WriteAllText(Path.Combine(_root, "not.ogg"), "RIFF and more text than a header");
            Assert.Equal(0, Vorbis.Channels(Path.Combine(_root, "not.ogg")));
            Assert.Equal(0, Vorbis.Channels(Path.Combine(_root, "missing.ogg")));
        }

        [Fact]
        public void Every_channel_is_summed_into_one()
        {
            Assert.Equal(new[] { "-v", "error", "-y", "-i", "in.ogg", "-af", "pan=mono|c0=c0+c1+c2", "-c:a", "pcm_f32le", "out.wav" },
                Vorbis.MixDownArguments("in.ogg", "out.wav", 3));
        }

        private string Con(string folder, string name)
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, name);
            File.WriteAllBytes(path, Encoding.ASCII.GetBytes("CON " + new string('\0', 64)));
            return path;
        }

        [Fact]
        public void Cons_are_known_by_their_first_bytes()
        {
            string folder = Path.Combine(_root, "Pink Floyd - Wish You Were Here");
            string con = Con(folder, "LL2_WishYouWereHere");
            File.WriteAllText(Path.Combine(folder, "song-browser.json"), "{}");
            Assert.Equal(new[] { con }, ConVideos.ConsIn(folder));
        }

        [Fact]
        public void A_songs_video_goes_beside_the_con_under_its_sub_name()
        {
            string folder = Path.Combine(_root, "Pack");
            string con = Con(folder, "MyPack_rb3con");
            var song = Dta.ReadSongs(Encoding.UTF8.GetBytes(TwoSongDta))[1];

            Assert.Equal(Path.Combine(folder, "journey_dsb.webm"), ConVideos.VideoPath(con, song));
            Assert.False(ConVideos.HasVideo(con, song));
            File.WriteAllText(Path.Combine(folder, "journey_dsb.mp4"), "");
            Assert.True(ConVideos.HasVideo(con, song));

            var other = Dta.ReadSongs(Encoding.UTF8.GetBytes(TwoSongDta))[0];
            Assert.False(ConVideos.HasVideo(con, other));
            File.WriteAllText(Path.Combine(folder, "MyPack_rb3con.webm"), ""); // one named for the CON covers all its songs
            Assert.True(ConVideos.HasVideo(con, other));
        }

        [Fact]
        public void A_con_folder_may_need_a_video_until_it_has_one()
        {
            string folder = Path.Combine(_root, "Single");
            Con(folder, "LL2_WishYouWereHere");
            Assert.True(SongVideos.MayNeedVideo(folder));
            File.WriteAllText(Path.Combine(folder, "wishyouwerehere.webm"), "");
            Assert.False(SongVideos.MayNeedVideo(folder));
            Assert.False(SongVideos.MayNeedVideo(Path.Combine(_root, "Missing")));
        }

        private sealed class FakeCon : IConFiles
        {
            public readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();
            public Stream Open(string conPath, string name) => Files.TryGetValue(name, out var b) ? new MemoryStream(b) : null;
        }

        [Fact]
        public void Each_song_in_a_con_gets_its_video_beside_it_unless_its_audio_is_encrypted()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return; // the stand-in chvideo is a shell script

            // The stand-in chvideo makes a video only when it finds the song's audio and song.ini in the folder it's given.
            string fake = Path.Combine(_root, "chvideo");
            File.WriteAllText(fake, "#!/bin/sh\n" +
                "if [ -f \"$2/song.ogg\" ] && grep -q '^artist = ' \"$2/song.ini\"; then cp \"$2/song.ogg\" \"$2/video.webm\"; " +
                "else echo '    1. X  ->  FAILED: no stems'; fi\n");
            File.SetUnixFileMode(fake, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            var con = new FakeCon();
            con.Files["songs/songs.dta"] = Encoding.UTF8.GetBytes(TwoSongDta);
            con.Files["songs/wishyouwerehere/wishyouwerehere.mogg"] = Mogg(0x0A, Ogg);
            con.Files["songs/journey_dsb/journey_dsb.mogg"] = Mogg(0x0B, Ogg); // encrypted

            string folder = Path.Combine(_root, "Pack");
            Con(folder, "MyPack_rb3con");
            string work = Path.Combine(_root, "work");
            var finder = new VideoFinder(fake, Path.Combine(_root, "logs"), inFlatpak: false, con, work);
            var run = finder.FindAsync(folder, "Pack", new VideoSettings());
            Assert.True(run.Wait(TimeSpan.FromSeconds(20)));
            var results = run.Result;

            Assert.Equal(2, results.Count);
            var floyd = results.Single(r => r.Name == "Pink Floyd - Wish You Were Here");
            Assert.True(floyd.Added);
            Assert.Equal(Ogg, File.ReadAllBytes(Path.Combine(folder, "wishyouwerehere.webm")));

            var journey = results.Single(r => r.Name == "Journey - Don't Stop Believin'");
            Assert.False(journey.Added);
            Assert.Equal("its audio is encrypted", journey.Reason);
            Assert.False(File.Exists(Path.Combine(folder, "journey_dsb.webm")));

            Assert.Empty(Directory.Exists(work) ? Directory.EnumerateFileSystemEntries(work) : Enumerable.Empty<string>());
            Assert.Equal(new byte[] { (byte) 'C', (byte) 'O', (byte) 'N', (byte) ' ' },
                File.ReadAllBytes(Path.Combine(folder, "MyPack_rb3con")).Take(4).ToArray()); // the CON is untouched

            // Run again: the song with a video is skipped, and only the encrypted one is tried.
            run = finder.FindAsync(folder, "Pack", new VideoSettings());
            Assert.True(run.Wait(TimeSpan.FromSeconds(20)));
            Assert.Equal("Journey - Don't Stop Believin'", Assert.Single(run.Result).Name);
        }
    
        // ------------------------------------------------------------ extracted CONs

        /// <summary>An extracted CON as Rhythmverse serves Rock Band customs zipped: songs/songs.dta and a folder per song.</summary>
        private string ExCon(string download)
        {
            string songs = Path.Combine(download, "songs");
            Directory.CreateDirectory(Path.Combine(songs, "wishyouwerehere", "gen"));
            Directory.CreateDirectory(Path.Combine(songs, "journey_dsb", "gen"));
            File.WriteAllText(Path.Combine(songs, "songs.dta"), TwoSongDta);
            File.WriteAllBytes(Path.Combine(songs, "wishyouwerehere", "wishyouwerehere.mogg"), Mogg(0x0A, Ogg));
            File.WriteAllBytes(Path.Combine(songs, "journey_dsb", "journey_dsb.mogg"), Mogg(0x0B, Ogg)); // encrypted
            File.WriteAllText(Path.Combine(songs, "wishyouwerehere", "wishyouwerehere.mid"), "MThd");
            return songs;
        }

        private string FakeChvideo()
        {
            string fake = Path.Combine(_root, "chvideo");
            File.WriteAllText(fake, "#!/bin/sh\n" +
                "if [ -f \"$2/song.ogg\" ] && grep -q '^artist = ' \"$2/song.ini\"; then cp \"$2/song.ogg\" \"$2/video.webm\"; " +
                "echo '  OK    X'; echo '        from https://youtu.be/AAAAAAAAAAA'; " +
                "else echo '    1. X  ->  FAILED: no stems'; fi\n");
            File.SetUnixFileMode(fake, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return fake;
        }

        [Fact]
        public void An_extracted_con_download_may_need_a_video_until_its_songs_have_one()
        {
            string download = Path.Combine(_root, "Pink Floyd - Wish You Were Here [x]");
            string songs = ExCon(download);
            Assert.True(SongVideos.MayNeedVideo(download));
            File.WriteAllText(Path.Combine(songs, "wishyouwerehere", "video.webm"), "");
            File.Delete(Path.Combine(songs, "journey_dsb", "journey_dsb.mogg")); // no audio: nothing to do for it
            Assert.False(SongVideos.MayNeedVideo(download));
            Assert.Equal(Path.Combine(songs, "songs.dta"), ExConVideos.SongListFor(Path.Combine(songs, "wishyouwerehere")));
        }

        [Fact]
        public void Each_song_of_an_extracted_con_gets_its_video_in_its_own_folder_unless_its_audio_is_encrypted()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return; // the stand-in chvideo is a shell script

            string download = Path.Combine(_root, "Download");
            string songs = ExCon(download);
            var finder = new VideoFinder(FakeChvideo(), Path.Combine(_root, "logs"), inFlatpak: false, null, Path.Combine(_root, "work"));

            var run = finder.FindAsync(download, "Download", new VideoSettings());
            Assert.True(run.Wait(TimeSpan.FromSeconds(20)));
            var floyd = run.Result.Single(r => r.Name == "Pink Floyd - Wish You Were Here");
            Assert.True(floyd.Added);
            Assert.False(floyd.IniChanged); // an extracted CON has no song.ini: no rescan needed
            Assert.Equal("https://youtu.be/AAAAAAAAAAA", floyd.Source);
            Assert.Equal(Path.Combine(songs, "wishyouwerehere"), floyd.SongKey);
            Assert.Equal(Ogg, File.ReadAllBytes(Path.Combine(songs, "wishyouwerehere", "video.webm")));
            Assert.Equal("its audio is encrypted", run.Result.Single(r => r.Name == "Journey - Don't Stop Believin'").Reason);
        }

        [Fact]
        public void One_song_of_an_extracted_con_can_be_asked_for_alone()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;

            string songs = ExCon(Path.Combine(_root, "Download"));
            File.WriteAllBytes(Path.Combine(songs, "journey_dsb", "journey_dsb.mogg"), Mogg(0x0A, Ogg));
            var song = new YargSongBrowser.Manage.LibrarySong
            {
                Artist = "Journey", Title = "Don't Stop Believin'", Kind = YargSongBrowser.Manage.SongKind.ExCon,
                Location = Path.Combine(songs, "journey_dsb"), SubName = "journey_dsb",
            };
            Assert.True(song.CanTakeVideo);
            Assert.False(song.HasVideo());
            Assert.Equal(songs, song.VideoFolder);
            Assert.Equal(Path.Combine(songs, "songs.dta"), song.VideoPackage);

            var finder = new VideoFinder(FakeChvideo(), Path.Combine(_root, "logs"), inFlatpak: false, null, Path.Combine(_root, "work"));
            var run = finder.FindAsync(song.VideoFolder, song.Display, new VideoSettings(), song.VideoPackage, song.SubName);
            Assert.True(run.Wait(TimeSpan.FromSeconds(20)));
            Assert.Equal("Journey - Don't Stop Believin'", Assert.Single(run.Result).Name);
            Assert.True(song.HasVideo());
            Assert.False(File.Exists(Path.Combine(songs, "wishyouwerehere", "video.webm"))); // the other song was left alone

            var deleted = YargSongBrowser.Manage.LibraryFiles.DeleteVideo(song);
            Assert.Equal(1, deleted.Deleted);
            Assert.False(deleted.IniRestored);
            Assert.False(song.HasVideo());
        }
    }
}
