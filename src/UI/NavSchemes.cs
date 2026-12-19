using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using YARG.Core.Input;
using YARG.Menu.Navigation;

namespace YargSongBrowser.UI
{
    /// <summary>
    /// Builds and pushes YARG navigation schemes (the controller actions and the help bar) on both v0.15.0 and newer
    /// nightlies. The two differ in signatures the compiler would bind to: <c>Entry</c>'s constructor gained a
    /// parameter, and <c>Navigator.PushScheme</c> returns <c>UniTaskVoid</c> on nightly but <c>void</c> on stable. So
    /// those two calls go through reflection, picking whichever overload this YARG has.
    /// </summary>
    internal static class NavSchemes
    {
        private static ConstructorInfo _entryCtor;
        private static MethodInfo _push;

        /// <summary>
        /// An entry that runs <paramref name="handler"/> when <paramref name="action"/> is pressed. The help bar shows
        /// <paramref name="localizationKey"/> through YARG's localization; an unknown key shows as typed (and YARG logs
        /// a warning).
        /// </summary>
        public static NavigationScheme.Entry Entry(MenuAction action, string localizationKey, Action handler)
        {
            _entryCtor ??= typeof(NavigationScheme.Entry).GetConstructors().FirstOrDefault(c =>
            {
                var p = c.GetParameters();
                return p.Length >= 3 && p[0].ParameterType == typeof(MenuAction) && p[1].ParameterType == typeof(string)
                       && p[2].ParameterType == typeof(Action);
            }) ?? throw new MissingMethodException("NavigationScheme.Entry(MenuAction, string, Action, ...)");

            var parameters = _entryCtor.GetParameters();
            var args = new object[parameters.Length];
            args[0] = action;
            args[1] = localizationKey;
            args[2] = handler;
            for (int i = 3; i < parameters.Length; i++)
            {
                var p = parameters[i];
                args[i] = p.HasDefaultValue ? p.DefaultValue
                    : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null;
            }
            return (NavigationScheme.Entry) _entryCtor.Invoke(args);
        }

        public static void Push(List<NavigationScheme.Entry> entries)
        {
            var scheme = new NavigationScheme(entries, true);
            _push ??= typeof(Navigator).GetMethod("PushScheme", new[] { typeof(NavigationScheme) })
                      ?? throw new MissingMethodException("Navigator.PushScheme(NavigationScheme)");
            _push.Invoke(Navigator.Instance, new object[] { scheme });
        }

        public static void Pop()
        {
            if (Navigator.Instance != null) Navigator.Instance.PopScheme();
        }
    }
}
