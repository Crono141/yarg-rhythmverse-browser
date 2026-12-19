using System;
using System.IO;
using System.Linq;
using System.Reflection;
using YargRhythmverseBrowser.Game;

namespace YargRhythmverseBrowser.Tools
{
    /// <summary>Prints which YARG hook targets exist in an install's managed DLLs. Exit code 1 if any are missing.</summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length != 1 || !File.Exists(Path.Combine(args[0], "Assembly-CSharp.dll")))
            {
                Console.Error.WriteLine("Usage: HookAudit <YARG_Data/Managed folder>");
                return 2;
            }

            string managed = Path.GetFullPath(args[0]);
            var dlls = Directory.GetFiles(managed, "*.dll");
            // The game's own mscorlib is the core assembly, so types resolve exactly as they do in YARG's Mono.
            using var context = new MetadataLoadContext(new PathAssemblyResolver(dlls), "mscorlib");

            var assemblies = dlls
                .Select(path =>
                {
                    try { return context.LoadFromAssemblyPath(path); }
                    catch { return null; } // native or otherwise unreadable DLLs
                })
                .Where(a => a != null)
                .ToList();

            var result = HookChecker.Check(assemblies);
            var missing = result.Missing.ToDictionary(m => m.Target, m => m.Problem);

            Console.WriteLine($"YARG managed folder: {managed}");
            foreach (var group in HookTargets.All.GroupBy(t => t.Feature))
            {
                Console.WriteLine();
                Console.WriteLine($"[{group.Key}]");
                foreach (var target in group)
                    Console.WriteLine(missing.TryGetValue(target, out var problem)
                        ? $"  MISSING  {target}  ({problem})"
                        : $"  ok       {target}");
            }

            Console.WriteLine();
            Console.WriteLine(result.Missing.Count == 0
                ? $"All {result.Checked} targets found."
                : $"{result.Missing.Count} of {result.Checked} targets missing. Features affected: {string.Join(", ", result.BrokenFeatures)}");
            return result.Missing.Count == 0 ? 0 : 1;
        }
    }
}
