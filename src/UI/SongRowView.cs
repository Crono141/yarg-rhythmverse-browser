// Adapted from YargNetplay (src/UI/OnlineRow.cs), https://github.com/Johnnycyan/YargNetplay, MIT License.

using System;
using YARG.Menu.Navigation;

namespace YargSongBrowser.UI
{
    /// <summary>A row in the Song Browser's list: YARG's profile row visuals with our own selection and confirm behavior.</summary>
    internal sealed class SongRowView : NavigatableBehaviour
    {
        public Action WhenSelected;
        public Action WhenConfirmed;

        protected override void OnSelectionChanged(bool selected)
        {
            base.OnSelectionChanged(selected);
            if (selected) WhenSelected?.Invoke();
        }

        public override void Confirm() => WhenConfirmed?.Invoke();
    }
}
