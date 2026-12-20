using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using YargSongBrowser.Downloads;
using YargSongBrowser.Sources;
using YargSongBrowser.Sources.Rhythmverse;

namespace YargSongBrowser.Tools
{
    /// <summary>
    /// Song source queries and downloads from a terminal, through the plugin's own code (sources, queue, installer):
    ///   search [text] [--source rhythmverse|encore] [--instrument drums] [--genre metal] [--author name] [--filter key=value]...
    ///          [--sort newest|downloads|title|artist|charter|length|year] [--asc|--desc] [--page N] [--records N] [--save file] [--no-cache]
    ///   download [text] [search options] --pick N | --id FILE_ID  [--to folder] [--no-video]
    ///   dictionary [--save file]   (Rhythmverse's filter labels)
    ///   filters [--save file]      (Rhythmverse's filter list)
    /// --save writes the raw response, to add as a test fixture (it skips the cache so the file is a real answer).
    /// </summary>
    internal static class Program
    {
        private static async Task<int> Main(string[] args)
        {
            if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
            {
                PrintUsage();
                return args.Length == 0 ? 2 : 0;
            }

            var options = Parse(args.Skip(1).ToList(), out var words);
            string save = options.TryGetValue("save", out var s) ? s.Last() : null;
            bool noCache = options.ContainsKey("no-cache") || save != null;

            var cache = noCache ? null : new ResponseCache(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YargSongBrowser", "cache"));
            using var rhythmverse = new RhythmverseSource(cache);
            bool noVideo = options.ContainsKey("no-video");
            using var encore = new YargSongBrowser.Sources.Encore.EncoreSource(cache, wantVideo: () => !noVideo);
            var sources = new SourceRegistry(rhythmverse, encore);
            string sourceId = options.TryGetValue("source", out var src) ? src.Last() : RhythmverseSource.SourceId;
            var source = sources.Get(sourceId);
            if (source == null)
            {
                Console.Error.WriteLine($"Unknown source \"{sourceId}\". Known: {string.Join(", ", sources.All.Select(x => x.Id))}");
                return 2;
            }

            try
            {
                switch (args[0])
                {
                    case "search":
                        await PrintSearch(source, BuildQuery(options, string.Join(" ", words)));
                        break;
                    case "download":
                        return await Download(source, sources, options, string.Join(" ", words));
                    case "preview":
                        return await Preview(cache, source, options, words);
                    case "dictionary":
                        Console.WriteLine((await rhythmverse.Client.GetDictionaryAsync()).Raw.ToString());
                        break;
                    case "filters":
                        Console.WriteLine((await rhythmverse.Client.GetFiltersAsync()).ToString());
                        break;
                    default:
                        PrintUsage();
                        return 2;
                }
            }
            catch (SourceException e)
            {
                Console.Error.WriteLine(e.Message);
                if (save != null && rhythmverse.Client.LastResponse != null) Save(save, rhythmverse.Client.LastResponse);
                return 1;
            }

            if (save != null && rhythmverse.Client.LastResponse != null) Save(save, rhythmverse.Client.LastResponse);
            return 0;
        }

        /// <summary>Searches like "search", picks one result, then downloads and installs it with the plugin's own queue.</summary>
        private static async Task<int> Download(ISongSource source, SourceRegistry sources, Dictionary<string, List<string>> options, string text)
        {
            var page = await source.SearchAsync(BuildQuery(options, text));
            SongFile song = null;
            if (options.TryGetValue("id", out var ids)) song = page.Songs.FirstOrDefault(x => x.FileId == ids.Last());
            else if (Int(options, "pick", 0) is int pick && pick >= 1 && pick <= page.Songs.Count) song = page.Songs[pick - 1];
            if (song == null)
            {
                Console.Error.WriteLine("Pick a result with --pick N (its row number in the search output) or --id FILE_ID.");
                return 2;
            }

            string root = options.TryGetValue("to", out var to) ? to.Last()
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "YARG Songs", "Downloads");
            Directory.CreateDirectory(root);
            Console.WriteLine($"{song.Artist} - {song.Title} [{song.Charter}] ({source.Name} {song.GameFormat}, {Size(song.SizeBytes)}) -> {root}");

            // Downloads in progress go outside the songs folder, so YARG never scans a partial one.
            string work = Path.Combine(Path.GetTempPath(), "YargSongBrowser-downloads");
            using var queue = new DownloadQueue(sources, new Installer(root), new InstalledIndex(root), work);
            var done = new TaskCompletionSource<DownloadItem>();
            DownloadState last = DownloadState.Queued;
            int lastPercent = -1;
            queue.Changed += item =>
            {
                if (item.State != last) { last = item.State; Console.WriteLine($"  {item.State}"); }
                if (item.State == DownloadState.Downloading && item.Progress is double p && (int) (p * 100) / 10 != lastPercent / 10)
                {
                    lastPercent = (int) (p * 100);
                    Console.WriteLine($"    {lastPercent}%  {Size(item.Bytes)} of {Size(item.Total)}");
                }
                if (item.IsFinished) done.TrySetResult(item);
            };
            queue.Enqueue(song);
            var result = await done.Task;
            switch (result.State)
            {
                case DownloadState.Installed:
                case DownloadState.AlreadyInstalled:
                    Console.WriteLine($"In {result.Folder}");
                    foreach (var file in Directory.GetFiles(result.Folder, "*", SearchOption.AllDirectories))
                        Console.WriteLine($"    {Path.GetRelativePath(result.Folder, file)}  {Size(new FileInfo(file).Length)}");
                    return 0;
                case DownloadState.External:
                    Console.WriteLine($"Hosted somewhere else; open it in a browser: {result.ExternalUrl}");
                    return 1;
                default:
                    Console.Error.WriteLine($"{result.State}: {result.Error}");
                    return 1;
            }
        }

        private static SearchQuery BuildQuery(Dictionary<string, List<string>> options, string text)
        {
            var query = new SearchQuery
            {
                Text = text,
                Page = Int(options, "page", 1),
                Records = Int(options, "records", 25),
                Sort = options.TryGetValue("sort", out var sort) ? ParseSort(sort.Last()) : SongSort.Newest,
                Descending = options.ContainsKey("desc") ? true : options.ContainsKey("asc") ? false : (bool?) null,
            };
            foreach (var key in new[] { "instrument", "genre", "author" })
                if (options.TryGetValue(key, out var values)) query.Filter(key, values.ToArray());
            if (options.TryGetValue("filter", out var raw))
            {
                foreach (var group in raw.Select(f => f.Split('=', 2)).Where(p => p.Length == 2).GroupBy(p => p[0]))
                    query.Filter(group.Key, group.Select(p => p[1]).ToArray());
            }
            return query;
        }

        private static async Task PrintSearch(ISongSource source, SearchQuery query)
        {
            var page = await source.SearchAsync(query);
            string mode = (query.Text ?? "").Trim().Length > 0 ? $"search \"{query.Text.Trim()}\"" : "browse";
            string filters = query.Filters.Count == 0 ? "" : " with " + string.Join(", ", query.Filters.Select(f => $"{f.Key}={string.Join("|", f.Value)}"));
            Console.WriteLine($"{source.Name} {mode}{filters}: {page.TotalFiltered} of {page.TotalAvailable} files match; page {page.Page}, {page.Songs.Count} shown.");
            Console.WriteLine();
            Console.WriteLine($"{"#",3} {"Artist - Title",-48} {"Charter",-20} {"Format",-7} {"Size",7}  G  B  D  V  K  {"Downloads",9}");
            int row = 0;
            foreach (var song in page.Songs)
            {
                row++;
                string name = Fit($"{song.Artist} - {song.Title}", 48);
                string size = song.SizeBytes is long bytes ? $"{bytes / 1048576.0:0.0}M" : "?";
                string diffs = string.Join(" ", new[] { "guitar", "bass", "drums", "vocals", "keys" }.Select(i => Diff(song.Difficulty(i))));
                string extra = song.IsExternal ? "  external: " + song.ExternalUrl : "";
                Console.WriteLine($"{row,3} {name,-48} {Fit(song.Charter, 20),-20} {song.GameFormat,-7} {size,7} {diffs}  {song.Downloads,9}{extra}");
            }
            if (page.HasMore) Console.WriteLine($"\nMore: --page {page.Page + 1}");
        }

        /// <summary>-1 is "not charted"; no value at all is shown as a dot.</summary>
        private static string Diff(int? value) => value is int v ? (v < 0 ? " -" : $"{v,2}") : " .";

        private static string Fit(string s, int width) => s.Length <= width ? s : s.Substring(0, width - 1) + "…";

        private static string Size(long? bytes) => bytes is long b ? $"{b / 1048576.0:0.0} MB" : "?";

        private static int Int(Dictionary<string, List<string>> options, string key, int fallback) =>
            options.TryGetValue(key, out var v) && int.TryParse(v.Last(), out int n) ? n : fallback;

        private static void Save(string path, string body)
        {
            File.WriteAllText(path, body);
            Console.Error.WriteLine($"Saved the raw response to {path}");
        }

        /// <summary>
        /// preview "Artist" "Title": the Deezer preview the browser would play. preview --search text: the same for
        /// the first rows of a search, to see how often a chart finds its preview.
        /// </summary>
        private static async Task<int> Preview(ResponseCache cache, ISongSource source, Dictionary<string, List<string>> options, List<string> words)
        {
            using var deezer = new YargSongBrowser.Previews.DeezerPreviews(cache);
            var pairs = new List<(string Artist, string Title)>();
            if (options.TryGetValue("search", out var text))
            {
                var page = await source.SearchAsync(BuildQuery(options, string.Join(" ", text)));
                pairs.AddRange(page.Songs.Take(int.TryParse(options.TryGetValue("count", out var c) ? c.Last() : "", out int n) ? n : 10)
                    .Select(x => (x.Artist, x.Title)));
            }
            else if (words.Count == 2) pairs.Add((words[0], words[1]));
            else
            {
                Console.Error.WriteLine("Usage: preview \"Artist\" \"Title\"   or   preview --search \"text\" [--count N]");
                return 2;
            }

            int found = 0;
            foreach (var (artist, title) in pairs)
            {
                var audio = await deezer.GetAudioAsync(artist, title, System.Threading.CancellationToken.None);
                if (audio != null) found++;
                Console.WriteLine($"{(audio != null ? $"{audio.Length / 1024,5} KB" : "   none")}  {artist} - {title}");
            }
            Console.WriteLine($"{found} of {pairs.Count} have a preview.");
            return 0;
        }

        private static SongSort ParseSort(string name) => name switch
        {
            "downloads" => SongSort.MostDownloaded,
            "title" or "song" => SongSort.Title,
            "artist" => SongSort.Artist,
            "charter" => SongSort.Charter,
            "length" or "duration" => SongSort.Length,
            "year" or "release" => SongSort.ReleaseDate,
            _ => SongSort.Newest,
        };

        /// <summary>--name value pairs (repeatable) and bare words. Flags without a value: --no-cache, --asc, --desc.</summary>
        private static Dictionary<string, List<string>> Parse(List<string> args, out List<string> words)
        {
            var flags = new HashSet<string> { "no-cache", "asc", "desc", "no-video" };
            var options = new Dictionary<string, List<string>>();
            words = new List<string>();
            for (int i = 0; i < args.Count; i++)
            {
                if (!args[i].StartsWith("--")) { words.Add(args[i]); continue; }
                string name = args[i].Substring(2);
                if (!options.TryGetValue(name, out var list)) options[name] = list = new List<string>();
                if (!flags.Contains(name) && i + 1 < args.Count) list.Add(args[++i]);
            }
            return options;
        }

        private static void PrintUsage()
        {
            Console.WriteLine("SongQuery: song source queries and downloads with the Song Browser plugin's own code.");
            Console.WriteLine("  search [text] [--source rhythmverse|encore] [--instrument drums] [--genre metal] [--author name]");
            Console.WriteLine("         [--filter key=value] [--sort newest|downloads|title|artist|charter|length|year] [--asc|--desc] [--page N] [--records N]");
            Console.WriteLine("         [--save file.json] [--no-cache]");
            Console.WriteLine("  download [text] [search options] --pick N | --id FILE_ID  [--to folder] [--no-video]");
            Console.WriteLine("         (default folder: ~/YARG Songs/Downloads)");
            Console.WriteLine("  preview \"Artist\" \"Title\" | preview --search text [--count N]   Deezer 30-second previews");
            Console.WriteLine("  dictionary [--save file.json]   Rhythmverse's filter labels");
            Console.WriteLine("  filters [--save file.json]      Rhythmverse's filter list");
            Console.WriteLine("Example: search \"Iron Maiden\" --instrument drums");
        }
    }
}
