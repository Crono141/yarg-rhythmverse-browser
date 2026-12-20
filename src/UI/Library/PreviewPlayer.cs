using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using YARG.Core.Audio;
using YARG.Settings;
using YargSongBrowser.Game;
using YargSongBrowser.Sources;

namespace YargSongBrowser.UI.Library
{
    /// <summary>
    /// Plays a 30-second preview of the selected song, the way the music library previews songs: after the selection
    /// has rested a moment, the clip fades in, loops with a fade at each end, and fades out when the selection moves.
    /// The audio comes from <see cref="Previews.DeezerPreviews"/> and plays through YARG's own audio engine
    /// (<c>GlobalAudioHandler.LoadCustomFile</c>) at the player's Preview Volume setting. Like YARG's own preview, the
    /// audio calls run off the main thread.
    /// </summary>
    internal sealed class PreviewPlayer
    {
        /// <summary>YARG's library waits 0.6 s before previewing; a lookup costs a request, so a little longer here.</summary>
        private const int RestMs = 900;
        private const double FadeSeconds = 1.0;

        private CancellationTokenSource _cancel;
        private SongFile _song;

        /// <summary>Starts previewing <paramref name="song"/> (null: stop). The same song again changes nothing.</summary>
        public void Select(SongFile song)
        {
            if (song == _song) return;
            _song = song;
            _cancel?.Cancel();
            _cancel = null;
            if (song == null || !Plugin.Previews.Value) return;
            _cancel = new CancellationTokenSource();
            _ = Run(song, _cancel.Token);
        }

        public void Stop() => Select(null);

        private static async Task Run(SongFile song, CancellationToken cancel)
        {
            StemMixer mixer = null;
            try
            {
                await Task.Delay(RestMs, cancel);
                var previews = BrowserServices.Instance.Previews;
                var audio = await Task.Run(() => previews.GetAudioAsync(song.Artist, song.Title, cancel), cancel);
                if (audio == null || cancel.IsCancellationRequested) return;

                float volume = PreviewVolume();
                mixer = await Task.Run(() => Load(song, audio, volume), cancel);
                if (mixer == null) return;

                // Loop the clip, fading in and out at each end, until the selection moves on.
                double length = mixer.Length;
                double fade = Math.Min(FadeSeconds, length / 4);
                var watch = new Stopwatch();
                while (!cancel.IsCancellationRequested)
                {
                    mixer.SetPosition(0);
                    mixer.FadeIn(volume, fade);
                    mixer.Play();
                    watch.Restart();
                    while (watch.Elapsed.TotalSeconds < length - fade && !cancel.IsCancellationRequested)
                        await Task.Delay(20).ConfigureAwait(false);
                    if (cancel.IsCancellationRequested) break;
                    mixer.FadeOut(fade);
                    await Task.Delay(TimeSpan.FromSeconds(fade)).ConfigureAwait(false);
                    mixer.Pause();
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Preview of {song}: {e.Message}");
            }
            finally
            {
                if (mixer != null) _ = FadeAndDispose(mixer);
            }
        }

        private static async Task FadeAndDispose(StemMixer mixer)
        {
            try
            {
                mixer.FadeOut(0.3);
                await Task.Delay(320).ConfigureAwait(false);
            }
            catch (Exception) { /* already gone */ }
            finally
            {
                try { mixer.Dispose(); }
                catch (Exception e) { Plugin.Log.LogWarning($"Disposing a preview: {e.Message}"); }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static StemMixer Load(SongFile song, byte[] audio, float volume) =>
            GlobalAudioHandler.LoadCustomFile("Song Browser preview: " + song.Title, new MemoryStream(audio, writable: false), 1f, volume);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float PreviewVolume()
        {
            try { return SettingsManager.Settings.PreviewVolume.Value; }
            catch (Exception) { return 0.25f; }
        }
    }
}
