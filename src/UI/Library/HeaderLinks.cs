using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace YargSongBrowser.UI.Library
{
    /// <summary>
    /// Makes parts of a text clickable with the mouse: the text marks them with TextMeshPro link tags
    /// (<c>&lt;link="sort"&gt;...&lt;/link&gt;</c>), and a click on one calls <see cref="Clicked"/> with its id
    /// (null for a click elsewhere on the text). Used on the sort bar: "SORTED BY ..." opens Sort By, the parts
    /// label opens the parts selector.
    /// </summary>
    internal sealed class HeaderLinks : MonoBehaviour, IPointerClickHandler
    {
        public TMP_Text Text;
        public Action<string> Clicked;

        public void OnPointerClick(PointerEventData eventData)
        {
            if (Text == null || Clicked == null) return;
            try
            {
                int index = TMP_TextUtilities.FindIntersectingLink(Text, eventData.position, eventData.pressEventCamera);
                Clicked(index >= 0 ? Text.textInfo.linkInfo[index].GetLinkID() : null);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Sort bar click: {e.Message}");
            }
        }
    }
}
