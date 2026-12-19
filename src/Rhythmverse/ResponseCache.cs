using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace YargRhythmverseBrowser.Rhythmverse
{
    /// <summary>
    /// Saved Rhythmverse responses and album art on disk, so going back to a page, or a cover seen before, costs no
    /// request. Each entry is a file named by a hash of its key; its age is the file's last-write time. Safe to use
    /// from several threads: a write goes to a temporary file first and then replaces the entry.
    /// </summary>
    public sealed class ResponseCache
    {
        /// <summary>List and search pages: short, so new uploads show up.</summary>
        public static readonly TimeSpan PageMaxAge = TimeSpan.FromMinutes(10);
        /// <summary>The filter dictionary and filter list change rarely.</summary>
        public static readonly TimeSpan DictionaryMaxAge = TimeSpan.FromDays(1);
        /// <summary>Album art practically never changes.</summary>
        public static readonly TimeSpan ArtMaxAge = TimeSpan.FromDays(30);

        private readonly string _folder;

        public ResponseCache(string folder)
        {
            _folder = folder;
            Directory.CreateDirectory(folder);
        }

        public string GetText(string key, TimeSpan maxAge)
        {
            var bytes = GetBytes(key, maxAge);
            return bytes == null ? null : Encoding.UTF8.GetString(bytes);
        }

        public void PutText(string key, string text) => PutBytes(key, Encoding.UTF8.GetBytes(text));

        public byte[] GetBytes(string key, TimeSpan maxAge)
        {
            string path = PathFor(key);
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || DateTime.UtcNow - info.LastWriteTimeUtc > maxAge) return null;
                return File.ReadAllBytes(path);
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        public void PutBytes(string key, byte[] bytes)
        {
            string path = PathFor(key);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, bytes);
                if (File.Exists(path)) File.Delete(path);
                File.Move(temp, path);
            }
            catch (IOException) { TryDelete(temp); } // a cache is best effort
            catch (UnauthorizedAccessException) { TryDelete(temp); }
        }

        /// <summary>Deletes entries older than <paramref name="maxAge"/>, to keep the folder from growing forever.</summary>
        public void Prune(TimeSpan maxAge)
        {
            try
            {
                foreach (var file in new DirectoryInfo(_folder).GetFiles())
                    if (DateTime.UtcNow - file.LastWriteTimeUtc > maxAge) TryDelete(file.FullName);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private string PathFor(string key)
        {
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(key));
                var name = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) name.Append(b.ToString("x2"));
                return Path.Combine(_folder, name.ToString());
            }
        }

        private static void TryDelete(string path)
        {
            try { File.Delete(path); } catch { /* best effort */ }
        }
    }
}
