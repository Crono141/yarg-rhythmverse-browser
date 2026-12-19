using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace YargRhythmverseBrowser.Game
{
    /// <summary>
    /// Checks <see cref="HookTargets.All"/> against a set of assemblies with plain reflection, never throwing.
    /// Unity-free on purpose: in game it runs over the loaded assemblies, offline (tools/HookAudit) over a
    /// MetadataLoadContext of an install's YARG_Data/Managed folder.
    /// </summary>
    internal static class HookChecker
    {
        private const BindingFlags AllDeclared =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        public sealed class Result
        {
            /// <summary>Targets that couldn't be found, with why.</summary>
            public readonly List<(HookTarget Target, string Problem)> Missing = new();
            public int Checked;

            /// <summary>Features with at least one missing target. Those features must stay switched off.</summary>
            public HashSet<string> BrokenFeatures => new(Missing.Select(m => m.Target.Feature));

            public bool IsFeatureAvailable(string feature) => Missing.All(m => m.Target.Feature != feature);
        }

        /// <param name="assemblies">Where to look for the target types.</param>
        public static Result Check(IEnumerable<Assembly> assemblies)
        {
            var list = assemblies.ToList();
            var result = new Result();
            foreach (var target in HookTargets.All)
            {
                result.Checked++;
                string problem;
                try
                {
                    problem = Find(target, list);
                }
                catch (Exception e)
                {
                    problem = $"{e.GetType().Name}: {e.Message}";
                }
                if (problem != null) result.Missing.Add((target, problem));
            }
            return result;
        }

        /// <returns>Null when found, else what is missing.</returns>
        private static string Find(HookTarget target, List<Assembly> assemblies)
        {
            var types = target.Type.Split('|').Select(name => FindType(name, assemblies)).Where(t => t != null).ToList();
            if (types.Count == 0) return "type not found";
            if (target.Kind == MemberKind.Type) return null;

            foreach (var type in types)
                if (HasMember(type, target.Member, target.Kind)) return null;
            return $"{target.Kind.ToString().ToLowerInvariant()} not found";
        }

        private static Type FindType(string fullName, List<Assembly> assemblies)
        {
            foreach (var assembly in assemblies)
            {
                Type type;
                try { type = assembly.GetType(fullName, false); }
                catch { continue; } // a dynamic or half-loaded assembly
                if (type != null) return type;
            }
            return null;
        }

        /// <summary>Looks through the type and its base types, so inherited members count.</summary>
        private static bool HasMember(Type type, string name, MemberKind kind)
        {
            for (var t = type; t != null; t = t.BaseType)
            {
                MemberInfo[] members;
                try { members = t.GetMembers(AllDeclared); }
                catch { return false; } // a base type in an assembly that isn't there (offline audit)

                foreach (var member in members)
                {
                    if (member.Name != name) continue;
                    switch (kind)
                    {
                        case MemberKind.Field when member.MemberType == MemberTypes.Field:
                        case MemberKind.Property when member.MemberType == MemberTypes.Property:
                        case MemberKind.Method when member.MemberType == MemberTypes.Method:
                            return true;
                    }
                }
            }
            return false;
        }
    }
}
