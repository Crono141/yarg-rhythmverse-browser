using System;
using System.Collections.Generic;

namespace YargSongBrowser.Downloads
{
    /// <summary>What a CON conversion achieved. <see cref="AnyProcessed"/> is the
    /// gate the installer uses: the extracted layout is only kept when at least
    /// one song was actually processed.</summary>
    public sealed class ConConversion
    {
        public bool AnyProcessed;
        public int SongCount;
        public List<string> Warnings = new List<string>();
    }

    /// <summary>A CON could not be converted at all (the package is unreadable
    /// or holds no songs). Soft problems are warnings inside
    /// <see cref="ConConversion"/>, never exceptions here.</summary>
    public sealed class ConConversionException : Exception
    {
        public ConConversionException(string message, Exception inner = null) : base(message, inner) { }
    }

    /// <summary>
    /// The external-processing hook: converts a Rock Band CON into YARG's
    /// extracted-package layout. Implemented against the colocated RbCon2Yarg
    /// library (<see cref="RbCon2YargConverter"/>); when that library is not
    /// next to the plugin, no implementation is used and CONs are stored as
    /// they are, exactly as before the hook existed. The hook never fails an
    /// install: an implementation that throws makes the installer fall back to
    /// storing the CON.
    /// </summary>
    public interface IConConverter
    {
        /// <summary>True when the external processing library is present and usable.</summary>
        bool Available { get; }

        /// <summary>
        /// Converts <paramref name="conPath"/> into <paramref name="destination"/>,
        /// which receives a <c>songs/</c> folder (YARG's extracted-package
        /// layout). The destination may already hold the downloaded CON; the
        /// caller cleans up whatever it does not keep.
        /// </summary>
        ConConversion Convert(string conPath, string destination);
    }
}
