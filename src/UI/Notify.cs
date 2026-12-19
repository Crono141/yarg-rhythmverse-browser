// Adapted from YargNetplay (src/UI/Notify.cs), https://github.com/Johnnycyan/YargNetplay, MIT License.

using System;
using System.Runtime.CompilerServices;
using YARG.Menu.Persistent;

namespace YargSongBrowser.UI
{
    /// <summary>YARG's own toasts, safe to call from any scene (and before the toast manager exists). Main thread only.</summary>
    internal static class Notify
    {
        public static void Info(string text, Action onClick = null) => Show(0, text, onClick);
        public static void Success(string text, Action onClick = null) => Show(1, text, onClick);
        public static void Warning(string text, Action onClick = null) => Show(2, text, onClick);
        public static void Error(string text, Action onClick = null) => Show(3, text, onClick);

        private static void Show(int kind, string text, Action onClick)
        {
            Plugin.Log.LogInfo("[toast] " + text);
            try { Toast(kind, text, onClick); }
            catch (Exception e) { Plugin.Log.LogWarning("Toast failed: " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Toast(int kind, string text, Action onClick)
        {
            switch (kind)
            {
                case 0: ToastManager.ToastInformation(text, onClick); break;
                case 1: ToastManager.ToastSuccess(text, onClick); break;
                case 2: ToastManager.ToastWarning(text, onClick); break;
                default: ToastManager.ToastError(text, onClick); break;
            }
        }
    }
}
