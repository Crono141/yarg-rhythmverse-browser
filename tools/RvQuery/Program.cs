using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using YargRhythmverseBrowser.Downloads;
using YargRhythmverseBrowser.Rhythmverse;

namespace YargRhythmverseBrowser.Tools
{
    /// <summary>
    /// Rhythmverse queries from a terminal, through the plugin's own client:
    ///   search [text] [--instrument drums] [--genre metal] [--author name] [--filter key=value]...
    ///          [--sort update_date|downloads|title|artist] [--asc] [--page N] [--records N] [--save file] [--no-cache]
    ///   download [text] [search options] --pick N | --id FILE_ID  [--to folder]
    ///   dictionary [--save file]
    ///   filters [--save file]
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
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YargRhythmverseBrowser", "cache"));
            using var client = new RhythmverseClient(cache: cache);

            try
            {
                switch (args[0])
                {
                    case "search":
                        await Search(client, options, string.Join(" ", words));
                        break;
                    case "download":
                        return await Download(client, options, string.Join(" ", words));
                    case "dictionary":
                        Console.WriteLine((await client.GetDictionaryAsync()).Raw.ToString());
                        break;
                    case "filters":
                        Console.WriteLine((await client.GetFiltersAsync()).ToString());
                        break;
                    default:
                        PrintUsage();
                        return 2;
                }
            }
            catch (RhythmverseException e)
            {
                Console.Error.WriteLine(e.Message);
                if (save != null && client.LastResponse != null) Save(save, client.LastResponse);
                return 1;
            }

            if (save != null && client.LastResponse != null) Save(save, client.LastResponse);
            return 0;
        }

        /// <summary>Searches like "search", picks one result, then downloads and installs it with the plugin's own queue.</summary>
        private static async Task<int> Download(RhythmverseClient client, Dictionary<string, List<string>> options, string text)
        {
            var page = await client.SearchAsync(BuildQuery(options, text));
            SongFile song = null;
            if (options.TryGetValue("id", out var ids)) song = page.Songs.FirstOrDefault(s => s.FileId == ids.Last());
            else if (Int(options, "pick", 0) is int pick && pick >= 1 && pick <= page.Songs.Count) song = page.Songs[pick - 1];
            if (song == null)
            {
                Console.Error.WriteLine("Pick a result with --pick N (its row number in the search output) or --id FILE_ID.");
                return 2;
            }

            string root = options.TryGetValue("to", out var to) ? to.Last()
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "YARG Songs", "Rhythmverse");
            Directory.CreateDirectory(root);
            Console.WriteLine($"{song.Artist} - {song.Title} [{song.Charter}] ({song.GameFormat}, {Size(song.SizeBytes)}) -> {root}");

            using var downloader = new Downloader();
            // Downloads in progress go outside the songs folder, so YARG never scans a partial one.
            string work = Path.Combine(Path.GetTempPath(), "YargRhythmverseBrowser-downloads");
            using var queue = new DownloadQueue(downloader, new Installer(root), new InstalledIndex(root), work);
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
                    Console.WriteLine($"Hosted outside Rhythmverse; open it in a browser: {result.ExternalUrl}");
                    return 1;
                default:
                    Console.Error.WriteLine($"{result.State}: {result.Error}");
                    return 1;
            }
        }

        private static string Size(long? bytes) => bytes is long b ? $"{b / 1048576.0:0.0} MB" : "?";

        private static async Task Search(RhythmverseClient client, Dictionary<string, List<string>> options, string text)
        {
            var query = BuildQuery(options, text);
            await PrintSearch(client, query);
        }

        private static SearchQuery BuildQuery(Dictionary<string, List<string>> options, string text)
        {
            var query = new SearchQuery
            {
                Text = text,
                Page = Int(options, "page", 1),
                Records = Int(options, "records", 25),
                SortBy = options.TryGetValue("sort", out var sort) ? sort.Last() : SortBy.Updated,
                Descending = !options.ContainsKey("asc"),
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

        private static async Task PrintSearch(RhythmverseClient client, SearchQuery query)
        {
            var page = await client.SearchAsync(query);
            string mode = RhythmverseClient.IsSearch(query) ? $"search \"{query.Text.Trim()}\"" : "browse";
            string filters = query.Filters.Count == 0 ? "" : " with " + string.Join(", ", query.Filters.Select(f => $"{f.Key}={string.Join("|", f.Value)}"));
            Console.WriteLine($"{mode}{filters}: {page.TotalFiltered} of {page.TotalAvailable} files match; page {page.Page}, {page.Songs.Count} shown.");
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

        private static int Int(Dictionary<string, List<string>> options, string key, int fallback) =>
            options.TryGetValue(key, out var v) && int.TryParse(v.Last(), out int n) ? n : fallback;

        private static void Save(string path, string body)
        {
            File.WriteAllText(path, body);
            Console.Error.WriteLine($"Saved the raw response to {path}");
        }

        /// <summary>--name value pairs (repeatable) and bare words. Flags without a value: --asc, --no-cache.</summary>
        private static Dictionary<string, List<string>> Parse(List<string> args, out List<string> words)
        {
            var flags = new HashSet<string> { "asc", "no-cache" };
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
            Console.WriteLine("RvQuery: Rhythmverse queries with the browser plugin's client.");
            Console.WriteLine("  search [text] [--instrument drums] [--genre metal] [--author name] [--filter key=value]");
            Console.WriteLine("         [--sort update_date|downloads|title|artist] [--asc] [--page N] [--records N]");
            Console.WriteLine("         [--save file.json] [--no-cache]");
            Console.WriteLine("  download [text] [search options] --pick N | --id FILE_ID  [--to folder]");
            Console.WriteLine("         (default folder: ~/YARG Songs/Rhythmverse)");
            Console.WriteLine("  dictionary [--save file.json]");
            Console.WriteLine("  filters [--save file.json]");
            Console.WriteLine("Example: search \"Iron Maiden\" --instrument drums");
        }
    }
}
