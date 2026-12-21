using System;
using System.IO;
using System.Runtime.CompilerServices;
using YARG.Core.IO;
using YargSongBrowser.Downloads;

namespace YargSongBrowser.Game
{
    /// <summary>
    /// Files inside a packed CON, read with YARG's own CON reader (YARG.Core's <c>CONFile</c> and <c>CONFileStream</c>),
    /// the one YARG plays CONs with. Only reads: the CON is never changed. Safe off the main thread (YARG scans CONs on
    /// worker threads). If a YARG update changes the reader, the hook check switches CON videos off.
    /// </summary>
    internal sealed class YargConFiles : IConFiles
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public Stream Open(string conPath, string name)
        {
            using (var file = new FileStream(conPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var listings = CONFile.TryParseListings(conPath, file);
                if (listings == null || !listings.FindListing(name, out var listing)) return null;
                return CONFileStream.CreateStream(conPath, listing);
            }
        }
    }
}
