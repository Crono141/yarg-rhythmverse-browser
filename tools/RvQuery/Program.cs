using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using YargRhythmverseBrowser.Rhythmverse;

namespace YargRhythmverseBrowser.Tools
{
    /// <summary>
    /// Rhythmverse queries from a terminal, through the plugin's own client:
    ///   search [text] [--instrument drums] [--genre metal] [--author name] [--filter key=value]...
    ///          [--sort update_date|downloads|title|artist] [--asc] [--page N] [--records N] [--save file] [--no-cache]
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

        private static async Task Search(RhythmverseClient client, Dictionary<string, List<string>> options, string text)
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

            var page = await client.SearchAsync(query);
            string mode = RhythmverseClient.IsSearch(query) ? $"search \"{query.Text.Trim()}\"" : "browse";
            string filters = query.Filters.Count == 0 ? "" : " with " + string.Join(", ", query.Filters.Select(f => $"{f.Key}={string.Join("|", f.Value)}"));
            Console.WriteLine($"{mode}{filters}: {page.TotalFiltered} of {page.TotalAvailable} files match; page {page.Page}, {page.Songs.Count} shown.");
            Console.WriteLine();
            Console.WriteLine($"{"Artist - Title",-48} {"Charter",-20} {"Format",-7} {"Size",7}  G  B  D  V  K  {"Downloads",9}");
            foreach (var song in page.Songs)
            {
                string name = Fit($"{song.Artist} - {song.Title}", 48);
                string size = song.SizeBytes is long bytes ? $"{bytes / 1048576.0:0.0}M" : "?";
                string diffs = string.Join(" ", new[] { "guitar", "bass", "drums", "vocals", "keys" }.Select(i => Diff(song.Difficulty(i))));
                string extra = song.IsExternal ? "  external: " + song.ExternalUrl : "";
                Console.WriteLine($"{name,-48} {Fit(song.Charter, 20),-20} {song.GameFormat,-7} {size,7} {diffs}  {song.Downloads,9}{extra}");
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
            Console.WriteLine("  dictionary [--save file.json]");
            Console.WriteLine("  filters [--save file.json]");
            Console.WriteLine("Example: search \"Iron Maiden\" --instrument drums");
        }
    }
}
