using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace YargSongBrowser.Downloads
{
    /// <summary>One song listed in a CON's <c>songs/songs.dta</c>.</summary>
    public sealed class DtaSong
    {
        /// <summary>The entry's own name (its first symbol).</summary>
        public string ShortName = "";
        public string Name = "";
        public string Artist = "";
        /// <summary>Where the song's files are inside the CON, without extension: <c>songs/&lt;sub&gt;/&lt;sub&gt;</c>.</summary>
        public string Location = "";

        /// <summary>
        /// The folder name in <see cref="Location"/> (<c>songs/&lt;sub&gt;/...</c>), which YARG uses to find a background
        /// for this song beside a packed CON (YARG.Core: <c>SongEntry.PackedRBCON</c>, <c>GetPackedConBackgroundNames</c>).
        /// </summary>
        public string SubName
        {
            get
            {
                if (!Location.StartsWith("songs/", StringComparison.Ordinal)) return ShortName;
                int end = Location.IndexOf('/', 6);
                return end > 6 ? Location.Substring(6, end - 6) : ShortName;
            }
        }

        public string Display => Artist.Length > 0 && Name.Length > 0 ? Artist + " - " + Name : ShortName;
    }

    /// <summary>
    /// A small reader for Rock Band's <c>songs.dta</c>: just enough to list each song's short name, title, artist and
    /// file location. It's a nested list: <c>(shortname (name "Title") (artist "Artist") (song (name "songs/x/x") ...))</c>,
    /// where keys may be bare or 'quoted' and <c>;</c> starts a comment.
    /// </summary>
    public static class Dta
    {
        private sealed class Node
        {
            public string Atom; // null for a list
            public readonly List<Node> Items = new List<Node>();
        }

        public static List<DtaSong> ReadSongs(byte[] bytes)
        {
            var songs = new List<DtaSong>();
            if (bytes == null) return songs;
            var root = Parse(Decode(bytes));
            foreach (var entry in root.Items.Where(n => n.Atom == null && n.Items.Count > 0 && n.Items[0].Atom != null))
            {
                var song = new DtaSong
                {
                    ShortName = entry.Items[0].Atom,
                    Name = Value(entry, "name") ?? "",
                    Artist = Value(entry, "artist") ?? "",
                    Location = Value(Child(entry, "song"), "name") ?? "",
                };
                if (song.Location.Length > 0) songs.Add(song);
            }
            return songs;
        }

        private static Node Child(Node list, string key) =>
            list?.Items.FirstOrDefault(n => n.Atom == null && n.Items.Count > 0 && n.Items[0].Atom == key);

        private static string Value(Node list, string key)
        {
            var child = Child(list, key);
            return child != null && child.Items.Count > 1 ? child.Items[1].Atom : null;
        }

        // Customs say which they use with (encoding utf8); older files are Latin-1. Invalid UTF-8 means Latin-1.
        private static string Decode(byte[] bytes)
        {
            try
            {
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                return Encoding.GetEncoding(28591).GetString(bytes);
            }
        }

        private static Node Parse(string text)
        {
            var stack = new Stack<Node>();
            var root = new Node();
            stack.Push(root);
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == ';')
                {
                    while (i < text.Length && text[i] != '\n') i++;
                    continue;
                }
                if (c == '(' || c == '{' || c == '[')
                {
                    var list = new Node();
                    stack.Peek().Items.Add(list);
                    stack.Push(list);
                    i++;
                    continue;
                }
                if (c == ')' || c == '}' || c == ']')
                {
                    if (stack.Count > 1) stack.Pop();
                    i++;
                    continue;
                }
                if (c == '"' || c == '\'')
                {
                    int end = text.IndexOf(c, i + 1);
                    if (end < 0) end = text.Length;
                    stack.Peek().Items.Add(new Node { Atom = text.Substring(i + 1, end - i - 1) });
                    i = end + 1;
                    continue;
                }
                int start = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i]) && "()[]{};\"'".IndexOf(text[i]) < 0) i++;
                stack.Peek().Items.Add(new Node { Atom = text.Substring(start, i - start) });
            }
            return root;
        }
    }

    /// <summary>
    /// Rock Band's <c>.mogg</c>: a header in front of an ordinary multichannel Ogg Vorbis stream. The first 32-bit value
    /// is the version, the second where the Ogg data starts. Only version 0x0A is plain; every other version is
    /// encrypted (YARG reads 0x0A and its own setlist's format), and those are left alone: this never decrypts.
    /// </summary>
    public static class Mogg
    {
        public const int Unencrypted = 0x0A;

        /// <summary>
        /// Copies the Ogg audio out of a mogg. Null on success, otherwise why not, for the player.
        /// </summary>
        public static string ExtractOgg(Stream mogg, Stream output)
        {
            var header = new byte[8];
            if (ReadFully(mogg, header, 8) < 8) return "its audio file is damaged";
            int version = BitConverter.ToInt32(header, 0);
            int start = BitConverter.ToInt32(header, 4);
            if (version != Unencrypted) return "its audio is encrypted";
            if (start < 8) return "its audio file is damaged";

            long skip = start - 8;
            var buffer = new byte[81920];
            while (skip > 0)
            {
                int read = mogg.Read(buffer, 0, (int) Math.Min(buffer.Length, skip));
                if (read <= 0) return "its audio file is damaged";
                skip -= read;
            }

            var magic = new byte[4];
            if (ReadFully(mogg, magic, 4) < 4 || Encoding.ASCII.GetString(magic) != "OggS") return "its audio isn't Ogg";
            output.Write(magic, 0, 4);
            int n;
            while ((n = mogg.Read(buffer, 0, buffer.Length)) > 0) output.Write(buffer, 0, n);
            return null;
        }

        private static int ReadFully(Stream stream, byte[] buffer, int count)
        {
            int total = 0;
            while (total < count)
            {
                int read = stream.Read(buffer, total, count - total);
                if (read <= 0) break;
                total += read;
            }
            return total;
        }
    }

    /// <summary>Facts from an Ogg Vorbis file's first page.</summary>
    public static class Vorbis
    {
        /// <summary>
        /// The channel count, from the identification header in the first Ogg page (<c>\x01vorbis</c>, then the
        /// version and the channel count); 0 if it isn't Ogg Vorbis. A mogg's audio has one channel per instrument
        /// track (14 in a full band song), which FFmpeg won't mix down to mono by itself.
        /// </summary>
        public static int Channels(string path)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    var page = new byte[27 + 255 + 16];
                    int read = stream.Read(page, 0, page.Length);
                    if (read < 27 || Encoding.ASCII.GetString(page, 0, 4) != "OggS") return 0;
                    int start = 27 + page[26];
                    if (read < start + 12 || page[start] != 1 || Encoding.ASCII.GetString(page, start + 1, 6) != "vorbis") return 0;
                    return page[start + 11];
                }
            }
            catch (Exception)
            {
                return 0;
            }
        }

        /// <summary>
        /// FFmpeg's arguments to mix every channel of <paramref name="input"/> into one, as 32-bit float WAV so the sum
        /// can't clip: <c>pan=mono|c0=c0+c1+...</c>.
        /// </summary>
        public static IReadOnlyList<string> MixDownArguments(string input, string output, int channels)
        {
            string sum = string.Join("+", Enumerable.Range(0, Math.Max(1, channels)).Select(c => "c" + c));
            return new[] { "-v", "error", "-y", "-i", input, "-af", "pan=mono|c0=" + sum, "-c:a", "pcm_f32le", output };
        }
    }

    /// <summary>Reading the files inside a CON. The game uses YARG's own CON reader; tests use a stand-in.</summary>
    public interface IConFiles
    {
        /// <summary>A file inside the CON, by its full name there (<c>songs/songs.dta</c>); null if it isn't there.</summary>
        Stream Open(string conPath, string name);
    }

    /// <summary>Videos for songs in a packed CON, which YARG looks for beside the CON file.</summary>
    public static class ConVideos
    {
        private static readonly string[] Extensions = { ".mp4", ".mov", ".webm", ".mkv" };

        /// <summary>A CON (or LIVE/PIRS) package, by its first four bytes: CONs are stored without an extension.</summary>
        public static bool IsCon(string path)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    var tag = new byte[4];
                    if (stream.Read(tag, 0, 4) < 4) return false;
                    string text = Encoding.ASCII.GetString(tag);
                    return text == "CON " || text == "LIVE" || text == "PIRS";
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static List<string> ConsIn(string folder) =>
            Directory.Exists(folder) ? Directory.EnumerateFiles(folder).Where(IsCon).ToList() : new List<string>();

        /// <summary>Where a song's video goes: <c>&lt;subName&gt;.webm</c> beside the CON, YARG's first choice for it.</summary>
        public static string VideoPath(string conPath, DtaSong song) =>
            Path.Combine(Path.GetDirectoryName(conPath) ?? "", song.SubName + ".webm");

        /// <summary>
        /// Whether YARG already has a video to play for this song: one named for the song, the CON, or the whole folder
        /// (<c>bg</c>, <c>background</c>, <c>video</c>), as YARG.Core looks for them.
        /// </summary>
        public static bool HasVideo(string conPath, DtaSong song)
        {
            string folder = Path.GetDirectoryName(conPath) ?? "";
            string conName = Path.GetFileName(conPath);
            var names = new[] { song.SubName, conName, Path.GetFileNameWithoutExtension(conPath), "bg", "background", "video" };
            return names.Distinct().Any(n => Extensions.Any(e => File.Exists(Path.Combine(folder, n + e))));
        }
    }

    /// <summary>
    /// Videos for an extracted CON: a <c>songs.dta</c> beside one folder per song (<c>&lt;sub&gt;/&lt;sub&gt;.mogg</c>,
    /// <c>.mid</c>, <c>gen/</c>), as Rhythmverse often serves Rock Band customs zipped. YARG (YARG.Core's
    /// <c>UnpackedConsolePackageEntry.LoadBackground</c>) plays <c>bg</c>, <c>background</c> or <c>video</c> from the
    /// song's own folder, and checks only the .mid's time, so a video added there needs no rescan.
    /// </summary>
    public static class ExConVideos
    {
        public const string DtaName = "songs.dta";

        /// <summary>Every songs.dta at or under <paramref name="root"/> (an extracted CON's song list).</summary>
        public static List<string> SongListsIn(string root)
        {
            if (!Directory.Exists(root)) return new List<string>();
            try
            {
                return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                    .Where(f => string.Equals(Path.GetFileName(f), DtaName, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }
            catch (Exception)
            {
                return new List<string>();
            }
        }

        /// <summary>The songs.dta of the extracted CON a song folder belongs to (in the folder above it), or null.</summary>
        public static string SongListFor(string songFolder)
        {
            string parent = Path.GetDirectoryName((songFolder ?? "").TrimEnd('/', '\\'));
            if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent)) return null;
            return Directory.EnumerateFiles(parent).FirstOrDefault(f => string.Equals(Path.GetFileName(f), DtaName, StringComparison.OrdinalIgnoreCase));
        }

        public static string SongFolder(string dtaPath, DtaSong song) => Path.Combine(Path.GetDirectoryName(dtaPath) ?? "", song.SubName);

        public static string MoggPath(string dtaPath, DtaSong song) => Path.Combine(SongFolder(dtaPath, song), song.SubName + ".mogg");

        public static List<DtaSong> Read(string dtaPath) => Dta.ReadSongs(File.ReadAllBytes(dtaPath));

        /// <summary>A quick check: some song of an extracted CON under <paramref name="root"/> has its mogg and no video.</summary>
        public static bool MayNeedVideo(string root)
        {
            foreach (string dta in SongListsIn(root))
            {
                try
                {
                    if (Read(dta).Any(s => File.Exists(MoggPath(dta, s)) && !SongVideos.HasVideo(SongFolder(dta, s)))) return true;
                }
                catch (Exception)
                {
                    // An unreadable song list: nothing to do there.
                }
            }
            return false;
        }
    }
}
