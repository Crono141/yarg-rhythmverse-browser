using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core;
using YARG.Core.Input;
using YARG.Core.Song;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YargSongBrowser.Browse;
using YargSongBrowser.Downloads;
using YargSongBrowser.Sources;
using Object = UnityEngine.Object;

namespace YargSongBrowser.UI.Library
{
    /// <summary>
    /// The music library's sidebar, filled from a song source's data instead of a library song: album art, source,
    /// charter, album, genre, year, length, content rating and YARG's own difficulty rings, with the green button
    /// reading Download Song. The objects are the cloned page's; their references come from YARG's <c>Sidebar</c>
    /// component (taken before that component is removed), so nothing here depends on child paths.
    /// </summary>
    internal sealed class SidebarView
    {
        /// <summary>How long a song must stay selected before its album art is fetched, so scrolling past doesn't fetch.</summary>
        private const int ArtDelayMs = 300;

        private readonly TextMeshProUGUI _album, _source, _charter, _genre, _subgenre, _year, _length;
        private readonly RawImage _albumCover, _albumCoverSmall;
        private readonly Image _sourceBackground, _charterBackground, _contentRatingImage;
        private readonly Sprite[] _contentRatingIcons;
        private readonly HelpBarButton _playButton;
        private readonly TextMeshProUGUI _playLabel;
        private readonly GameObject _difficultiesDisplay, _albumTitleContainer, _timeContainer, _sourceContainer,
            _charterContainer, _genreContainer, _genreSpacer;
        private readonly List<DifficultyRing> _rings = new List<DifficultyRing>();

        private SongFile _shown;
        private TextMeshProUGUI _details;
        private CancellationTokenSource _artCancel;
        private Texture2D _art;
        private string _shownButton;

        /// <summary>Reads YARG's Sidebar component's references. Call before that component is destroyed.</summary>
        public SidebarView(Component sidebar, Action onDownload)
        {
            T Get<T>(string field) where T : class => AccessTools.Field(sidebar.GetType(), field)?.GetValue(sidebar) as T;

            _album = Get<TextMeshProUGUI>("_album");
            _source = Get<TextMeshProUGUI>("_source");
            _charter = Get<TextMeshProUGUI>("_charter");
            _genre = Get<TextMeshProUGUI>("_genre");
            _subgenre = Get<TextMeshProUGUI>("_subgenre");
            _year = Get<TextMeshProUGUI>("_year");
            _length = Get<TextMeshProUGUI>("_length");
            _albumCover = Get<RawImage>("_albumCover");
            _albumCoverSmall = Get<RawImage>("_albumCoverSmall");
            _sourceBackground = Get<Image>("_sourceBackground");
            _charterBackground = Get<Image>("_charterBackground");
            _contentRatingImage = Get<Image>("_contentRatingImage");
            _contentRatingIcons = Get<Sprite[]>("_contentRatingIcons") ?? Array.Empty<Sprite>();
            _playButton = Get<HelpBarButton>("_playButton");
            _difficultiesDisplay = Get<GameObject>("_difficultiesDisplay");
            _albumTitleContainer = Get<GameObject>("_albumTitleContainer");
            _timeContainer = Get<GameObject>("_timeContainer");
            _sourceContainer = Get<GameObject>("_sourceContainer");
            _charterContainer = Get<GameObject>("_charterContainer");
            _genreContainer = Get<GameObject>("_genreContainer");
            _genreSpacer = Get<GameObject>("_genreSpacer");

            // The favorite heart is for library songs.
            var favorite = Get<Component>("_favoriteButton");
            if (favorite != null) favorite.gameObject.SetActive(false);

            var ringPrefab = Get<GameObject>("_difficultyRingPrefab");
            var top = Get<Transform>("_difficultyRingsTopContainer");
            var bottom = Get<Transform>("_difficultyRingsBottomContainer");
            if (ringPrefab != null && top != null && bottom != null)
            {
                for (int i = 0; i < 10; i++)
                {
                    var go = Object.Instantiate(ringPrefab, i < 5 ? top : bottom);
                    // A ring click filters YARG's own music library search; here it would reach the wrong page.
                    foreach (var graphic in go.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
                    _rings.Add(go.GetComponent<DifficultyRing>());
                }
            }

            if (_playButton != null)
            {
                _playButton.SetInfoFromSchemeEntry(new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Confirm", onDownload));
                _playButton.SetDefaultButtonState(HelpBarButton.ButtonState.HOVER);
                _playLabel = FindLabel(_playButton.transform);
            }
        }

        private static TextMeshProUGUI FindLabel(Transform button)
        {
            foreach (var text in button.GetComponentsInChildren<TextMeshProUGUI>(true))
                if (text.name == "Button Label") return text;
            return null;
        }

        // ------------------------------------------------------------ song

        public void Show(SongFile song)
        {
            if (song == _shown) return;
            _shown = song;
            CancelArt();
            ClearArt();
            if (song == null)
            {
                Clear();
                return;
            }

            SetText(_albumTitleContainer, _album, song.Album);
            SetText(_sourceContainer, _source, Icons.SourceName(song.Origin));
            SetText(_charterContainer, _charter, song.Charter);

            string genre = TitleCase(song.Genre), subgenre = TitleCase(song.Subgenre);
            if (_genreContainer != null) _genreContainer.SetActive(genre.Length > 0 || subgenre.Length > 0);
            if (_genre != null) _genre.text = SongRow.Escape(genre) + (subgenre.Length > 0 && genre.Length > 0 ? ", " : "");
            if (_subgenre != null) _subgenre.text = SongRow.Escape(subgenre);
            if (_genreSpacer != null) _genreSpacer.SetActive(subgenre.Length > 0);

            if (_timeContainer != null) _timeContainer.SetActive(true);
            if (_year != null) _year.text = song.Year is long year && year > 0 ? year.ToString(CultureInfo.InvariantCulture) : "";
            if (_length != null) _length.text = Length(song.SongLengthSeconds);
            if (_contentRatingImage != null && _contentRatingIcons.Length >= 5)
                _contentRatingImage.sprite = _contentRatingIcons[RatingIndex(song.Rating)];

            var icon = Icons.Source(song.Origin);
            if (_sourceBackground != null) { _sourceBackground.enabled = icon != null; _sourceBackground.sprite = icon; }
            if (_charterBackground != null) { _charterBackground.enabled = icon != null; _charterBackground.sprite = icon; }

            ShowRings(song);

            _artCancel = new CancellationTokenSource();
            _ = LoadArtAsync(song, _artCancel.Token);
        }

        /// <summary>
        /// The Downloads screen's details (date, status, why it failed, its video, its folder), shown where the difficulty
        /// rings are, which mean nothing there. Null puts the rings back. Call after <see cref="Show"/>.
        /// </summary>
        public void ShowDetails(string text)
        {
            if (_difficultiesDisplay == null) return;
            if (text == null)
            {
                if (_details != null && _details.gameObject.activeSelf)
                {
                    _details.gameObject.SetActive(false);
                    _difficultiesDisplay.SetActive(_rings.Count >= 10 && _shown != null);
                }
                return;
            }

            if (_details == null) _details = BuildDetails();
            if (_details == null) return;
            _difficultiesDisplay.SetActive(false);
            _details.gameObject.SetActive(true);
            if (_details.text != text) _details.text = text;
        }

        private TextMeshProUGUI BuildDetails()
        {
            try
            {
                var rings = (RectTransform) _difficultiesDisplay.transform;
                var go = new GameObject("Download Details", typeof(RectTransform));
                go.transform.SetParent(rings.parent, false);
                go.transform.SetSiblingIndex(rings.GetSiblingIndex() + 1);
                var rect = (RectTransform) go.transform;
                rect.anchorMin = rings.anchorMin;
                rect.anchorMax = rings.anchorMax;
                rect.pivot = rings.pivot;
                rect.anchoredPosition = rings.anchoredPosition;
                rect.sizeDelta = rings.sizeDelta;
                var layout = go.AddComponent<LayoutElement>();
                layout.preferredHeight = layout.minHeight = Mathf.Max(rings.rect.height, 180f);
                layout.flexibleWidth = 1;

                var text = go.AddComponent<TextMeshProUGUI>();
                if (_album != null)
                {
                    text.font = _album.font;
                    text.fontSharedMaterial = _album.fontSharedMaterial;
                    text.color = _album.color;
                }
                text.fontSize = 24;
                text.alignment = TextAlignmentOptions.TopLeft;
                text.textWrappingMode = TextWrappingModes.Normal;
                text.overflowMode = TextOverflowModes.Ellipsis;
                text.richText = true;
                text.raycastTarget = false;
                return text;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Couldn't add the download details to the sidebar: {e.Message}");
                return null;
            }
        }

        /// <summary>The green button: Download Song, its progress, or why it can't be pressed.</summary>
        public void SetButton(string label, bool enabled)
        {
            if (_playButton == null) return;
            string state = label + "|" + enabled;
            if (state == _shownButton) return;
            _shownButton = state;
            if (_playLabel != null) _playLabel.text = label;
            if (enabled) _playButton.EnableButton();
            else _playButton.DisableButton();
        }

        private void Clear()
        {
            foreach (var go in new[] { _albumTitleContainer, _sourceContainer, _charterContainer, _genreContainer, _timeContainer })
                if (go != null) go.SetActive(false);
            if (_sourceBackground != null) _sourceBackground.enabled = false;
            if (_charterBackground != null) _charterBackground.enabled = false;
            if (_difficultiesDisplay != null) _difficultiesDisplay.SetActive(false);
            SetButton("Download Song", false);
        }

        private static void SetText(GameObject container, TextMeshProUGUI label, string text)
        {
            if (container != null) container.SetActive(!string.IsNullOrEmpty(text));
            if (label != null) label.text = SongRow.Escape(text ?? "");
        }

        private static string TitleCase(string s) =>
            string.IsNullOrWhiteSpace(s) ? "" : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s.Trim());

        private static string Length(long? seconds)
        {
            if (!(seconds is long s) || s <= 0) return "";
            var time = TimeSpan.FromSeconds(s);
            return time.Hours > 0 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");
        }

        /// <summary>YARG's rating icons: 0 unspecified, 1 family friendly, 2 supervision recommended, 3 mature, 4 sensitive.</summary>
        private static int RatingIndex(string code) => code switch
        {
            "ff" => 1,
            "sr" => 2,
            "m" => 3,
            _ => 0,
        };

        // ------------------------------------------------------------ difficulty rings

        /// <summary>
        /// The library's ring layout (Sidebar.UpdateDifficulties): guitar, bass, drums, keys, vocals on top; pro guitar or
        /// co-op, pro bass or rhythm, 6-fret or elite drums, pro keys, band below. The source's tier (0 to 6 or 7, -1 for
        /// no part) goes in as YARG's intensity, which picks the ring count and color the same way.
        /// </summary>
        private void ShowRings(SongFile song)
        {
            if (_rings.Count < 10)
            {
                if (_difficultiesDisplay != null) _difficultiesDisplay.SetActive(false);
                return;
            }
            if (_difficultiesDisplay != null) _difficultiesDisplay.SetActive(true);

            Ring(0, "guitar", Instrument.FiveFretGuitar, song, "guitar");
            Ring(1, "bass", Instrument.FiveFretBass, song, "bass");
            Ring(2, "drums", Instrument.FourLaneDrums, song, "drums");
            Ring(3, "keys", Instrument.Keys, song, "keys");
            if (Has(song, "vocals_harm")) Ring(4, "harmVocals", Instrument.Harmony, song, "vocals_harm");
            else Ring(4, "vocals", Instrument.Vocals, song, "vocals");

            if (Has(song, "proguitar")) Ring(5, "realGuitar", Instrument.ProGuitar_17Fret, song, "proguitar");
            else Ring(5, "guitarCoop", Instrument.FiveFretCoopGuitar, song, "guitar_coop");
            if (Has(song, "probass")) Ring(6, "realBass", Instrument.ProBass_17Fret, song, "probass");
            else Ring(6, "rhythm", Instrument.FiveFretRhythm, song, "rhythm");
            if (Has(song, "guitarghl")) Ring(7, "guitar6", Instrument.SixFretGuitar, song, "guitarghl");
            else Ring(7, "eliteDrums", Instrument.EliteDrums, song, "drums_elite");
            Ring(8, "realKeys", Instrument.ProKeys, song, "prokeys");
            Ring(9, "band", Instrument.Band, song, "band");
        }

        private static bool Has(SongFile song, string part) => song.Difficulty(part) is int tier && tier >= 0;

        private void Ring(int index, string icon, Instrument instrument, SongFile song, string part)
        {
            var ring = _rings[index];
            if (ring == null) return;
            ring.gameObject.SetActive(true);
            var values = PartValues.Default;
            if (song.Difficulty(part) is int tier && tier >= 0)
            {
                values.SubTracks = 0x0F; // charted; the source doesn't say which difficulties, so all four
                values.Intensity = (sbyte) Math.Min(tier, sbyte.MaxValue);
            }
            try { ring.SetInfo(icon, instrument, values); }
            catch (Exception e) { Plugin.Log.LogWarning($"Difficulty ring {icon}: {e.Message}"); }
        }

        // ------------------------------------------------------------ album art

        private async Task LoadArtAsync(SongFile song, CancellationToken cancel)
        {
            try
            {
                await Task.Delay(ArtDelayMs, cancel);
                var bytes = await BrowserServicesArt(song, cancel);
                if (cancel.IsCancellationRequested || song != _shown || bytes == null) return;

                var texture = new Texture2D(2, 2);
                if (!texture.LoadImage(bytes))
                {
                    Object.Destroy(texture);
                    return;
                }
                ClearArt();
                _art = texture;
                SetCover(_albumCover, texture, 0.05f);
                SetCover(_albumCoverSmall, texture, 1f);
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Album art for {song}: {e.Message}");
            }
        }

        /// <summary>Fetched on the thread pool; the continuation comes back to the main thread.</summary>
        private static Task<byte[]> BrowserServicesArt(SongFile song, CancellationToken cancel) =>
            Task.Run(() => Game.BrowserServices.Instance.Sources.Get(song.Source)?.GetAlbumArtAsync(song, cancel) ?? Task.FromResult<byte[]>(null), cancel);

        private void CancelArt()
        {
            _artCancel?.Cancel();
            _artCancel = null;
        }

        private void ClearArt()
        {
            SetCover(_albumCover, null, 0.05f);
            SetCover(_albumCoverSmall, null, 1f);
            if (_art != null) Object.Destroy(_art);
            _art = null;
        }

        private static void SetCover(RawImage image, Texture2D texture, float alpha)
        {
            if (image == null) return;
            image.texture = texture;
            image.uvRect = new Rect(0f, 0f, 1f, 1f); // LoadImage textures are upright (YARG's own covers are flipped)
            image.color = texture != null ? new Color(1f, 1f, 1f, alpha) : Color.clear;
        }

        /// <summary>When the page closes: stop fetching and free the texture.</summary>
        public void Release()
        {
            CancelArt();
            ClearArt();
            _shown = null;
        }
    }
}
