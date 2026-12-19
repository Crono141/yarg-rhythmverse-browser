using System;
using System.IO;
using System.Text;

namespace YargRhythmverseBrowser.Downloads
{
    /// <summary>What a downloaded file is, decided by its first bytes, never its name (Rhythmverse names are unreliable).</summary>
    public enum PayloadKind
    {
        Unknown,
        /// <summary>A Rock Band package: CON, LIVE or PIRS. YARG reads these as they are.</summary>
        Con,
        Zip,
        SevenZip,
        Rar,
        /// <summary>A .sng song package (Clone Hero / YARG). YARG reads these as they are.</summary>
        Sng,
        /// <summary>A web page: an error page, or a download page instead of the file.</summary>
        Html,
    }

    public static class Payload
    {
        public const int HeaderLength = 16;

        public static PayloadKind Detect(byte[] head)
        {
            if (head == null || head.Length < 4) return PayloadKind.Unknown;
            if (StartsWith(head, "CON ") || StartsWith(head, "LIVE") || StartsWith(head, "PIRS")) return PayloadKind.Con;
            if (StartsWith(head, 0x50, 0x4B, 0x03, 0x04) || StartsWith(head, 0x50, 0x4B, 0x05, 0x06)) return PayloadKind.Zip;
            if (StartsWith(head, 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C)) return PayloadKind.SevenZip;
            if (StartsWith(head, "Rar!\x1A\x07")) return PayloadKind.Rar;
            if (StartsWith(head, "SNGPKG")) return PayloadKind.Sng;

            string text = Encoding.ASCII.GetString(head).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            if (text.StartsWith("<", StringComparison.Ordinal)) return PayloadKind.Html;
            return PayloadKind.Unknown;
        }

        public static PayloadKind Detect(string path)
        {
            var head = new byte[HeaderLength];
            int read;
            using (var stream = File.OpenRead(path)) read = stream.Read(head, 0, head.Length);
            if (read < head.Length) Array.Resize(ref head, read);
            return Detect(head);
        }

        private static bool StartsWith(byte[] data, string ascii) => StartsWith(data, Encoding.ASCII.GetBytes(ascii));

        private static bool StartsWith(byte[] data, params byte[] prefix)
        {
            if (data.Length < prefix.Length) return false;
            for (int i = 0; i < prefix.Length; i++)
                if (data[i] != prefix[i]) return false;
            return true;
        }
    }
}
