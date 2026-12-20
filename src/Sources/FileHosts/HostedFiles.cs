using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SharpCompress.Common;
using SharpCompress.Writers;
using YargSongBrowser.Previews;

namespace YargSongBrowser.Sources.FileHosts
{
    public enum HostKind { None, DriveFile, DriveFolder, Dropbox }

    /// <summary>A community file host link a chart points at, as far as the browser can download it.</summary>
    public sealed class HostLink
    {
        public HostKind Kind;
        public string Id = "";
        /// <summary>Old Drive links carry a resource key; those can't be listed or fetched without signing in.</summary>
        public string ResourceKey = "";
        public string Url = "";

        private static readonly Regex DriveFileId = new Regex(@"/file/d/([A-Za-z0-9_-]{10,})");
        private static readonly Regex DriveFolderId = new Regex(@"/folders/([A-Za-z0-9_-]{10,})");
        private static readonly Regex DriveQueryId = new Regex(@"[?&]id=([A-Za-z0-9_-]{10,})");
        private static readonly Regex DriveResourceKey = new Regex(@"[?&]resourcekey=([A-Za-z0-9_-]+)");

        public static HostLink Parse(string url)
        {
            var link = new HostLink { Url = url ?? "" };
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "https" && uri.Scheme != "http")) return link;
            string host = uri.Host.ToLowerInvariant();
            if (host == "drive.google.com" || host == "docs.google.com")
            {
                Match m;
                if ((m = DriveFolderId.Match(url)).Success) link.Kind = HostKind.DriveFolder;
                else if ((m = DriveFileId.Match(url)).Success) link.Kind = HostKind.DriveFile;
                else if ((m = DriveQueryId.Match(url)).Success) link.Kind = HostKind.DriveFile; // open?id=, uc?id=
                else return link;
                link.Id = m.Groups[1].Value;
                var key = DriveResourceKey.Match(url);
                if (key.Success) link.ResourceKey = key.Groups[1].Value;
            }
            else if (host == "www.dropbox.com" || host == "dropbox.com")
            {
                link.Kind = HostKind.Dropbox;
            }
            return link;
        }

        /// <summary>Whether the browser can download from this link itself (otherwise it opens in the web browser).</summary>
        public bool Downloadable => Kind != HostKind.None && ResourceKey.Length == 0;
    }

    /// <summary>
    /// Downloads charts that Rhythmverse lists on community file hosts (Crono141, 2026-12-20): Google Drive files and
    /// shared folders, and Dropbox links. Checked live: most Drive links are a folder holding one loose chart
    /// (song.ini, notes.chart or notes.mid, audio, album art); those files are fetched one by one and zipped for the
    /// installer. A folder holding one archive or CON gives that file. A folder of several songs gives the entry named
    /// after the song, or nothing (the player opens it in the browser instead). One file at a time.
    /// </summary>
    public sealed class HostedDownloader : IDisposable
    {
        private const int MaxFolderFiles = 40;
        private const int MaxDepth = 2;

        private static readonly HashSet<string> ChartFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "song.ini", "notes.mid", "notes.midi", "notes.chart" };
        private static readonly HashSet<string> PackageExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".zip", ".rar", ".7z", ".sng" };

        private readonly HttpClient _http;

        public HostedDownloader(HttpMessageHandler handler = null, string userAgent = Rhythmverse.RhythmverseClient.DefaultUserAgent)
        {
            _http = handler != null ? new HttpClient(handler, disposeHandler: false) : new HttpClient();
            _http.Timeout = TimeSpan.FromMinutes(10);
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        }

        /// <summary>
        /// Downloads the chart behind <paramref name="url"/> to <paramref name="destination"/> (a file the installer
        /// recognizes: archive, CON or .sng). Throws <see cref="ExternalFileException"/> when it can't be done here.
        /// </summary>
        public async Task DownloadAsync(string url, string title, string destination, IProgress<(long Bytes, long? Total)> progress, CancellationToken cancel)
        {
            var link = HostLink.Parse(url);
            if (!link.Downloadable) throw new ExternalFileException(url);
            switch (link.Kind)
            {
                case HostKind.DriveFile:
                    await DriveFileAsync(link.Id, destination, progress, 0, cancel).ConfigureAwait(false);
                    break;
                case HostKind.DriveFolder:
                    await DriveFolderAsync(link.Id, title, destination, progress, cancel).ConfigureAwait(false);
                    break;
                case HostKind.Dropbox:
                    await FetchAsync(DropboxDirect(url), destination, progress, 0, cancel, "Dropbox").ConfigureAwait(false);
                    break;
            }
        }

        /// <summary>The same Dropbox link with <c>dl=1</c>, which serves the file itself.</summary>
        public static string DropboxDirect(string url)
        {
            if (Regex.IsMatch(url, @"[?&]dl=\d")) return Regex.Replace(url, @"([?&])dl=\d", "${1}dl=1");
            return url + (url.Contains("?") ? "&" : "?") + "dl=1";
        }

        // ------------------------------------------------------------ Google Drive

        private const string DriveDownload = "https://drive.usercontent.google.com/download";
        private static readonly Regex FormAction = new Regex(@"<form[^>]*id=""download-form""[^>]*action=""([^""]+)""", RegexOptions.IgnoreCase);
        private static readonly Regex HiddenInput = new Regex(@"<input[^>]*type=""hidden""[^>]*name=""([^""]+)""[^>]*value=""([^""]*)""", RegexOptions.IgnoreCase);

        /// <returns>Bytes written.</returns>
        private async Task<long> DriveFileAsync(string id, string destination, IProgress<(long, long?)> progress, long before, CancellationToken cancel)
        {
            string url = $"{DriveDownload}?id={Uri.EscapeDataString(id)}&export=download";
            var (written, page) = await TryFetchAsync(url, destination, progress, before, cancel).ConfigureAwait(false);
            if (page == null) return written;

            // Big files get "Google Drive can't scan this file for viruses": a form whose fields confirm the download.
            string confirm = ConfirmUrl(page);
            if (confirm != null)
            {
                (written, page) = await TryFetchAsync(confirm, destination, progress, before, cancel).ConfigureAwait(false);
                if (page == null) return written;
            }
            throw new IOException(DrivePageProblem(page));
        }

        /// <summary>The download address from Drive's virus-scan warning page, or null if the page isn't one.</summary>
        public static string ConfirmUrl(string html)
        {
            var action = FormAction.Match(html);
            if (!action.Success) return null;
            var fields = HiddenInput.Matches(html).Cast<Match>()
                .Select(m => Uri.EscapeDataString(WebUtility.HtmlDecode(m.Groups[1].Value)) + "=" + Uri.EscapeDataString(WebUtility.HtmlDecode(m.Groups[2].Value)));
            return WebUtility.HtmlDecode(action.Groups[1].Value) + "?" + string.Join("&", fields);
        }

        private static string DrivePageProblem(string html)
        {
            if (html.IndexOf("quota", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Google Drive says this file has been downloaded too often today. Try again later, or open its link.";
            if (html.IndexOf("ServiceLogin", StringComparison.Ordinal) >= 0 || html.IndexOf("accounts.google.com", StringComparison.Ordinal) >= 0)
                return "This Google Drive file isn't shared publicly.";
            return "Google Drive sent a web page instead of the file.";
        }

        /// <summary>A shared folder's entries, from Drive's embedded folder view (no sign-in needed for public folders).</summary>
        public static List<(string Id, string Name, bool IsFolder)> ParseFolder(string html)
        {
            var entries = new List<(string, string, bool)>();
            foreach (Match m in Regex.Matches(html,
                         @"<div class=""flip-entry"" id=""entry-([^""]+)"".*?<a href=""([^""]+)"".*?<div class=""flip-entry-title"">([^<]*)</div>",
                         RegexOptions.Singleline))
            {
                entries.Add((m.Groups[1].Value, WebUtility.HtmlDecode(m.Groups[3].Value).Trim(), m.Groups[2].Value.Contains("/folders/")));
            }
            return entries;
        }

        /// <summary>What to fetch from a folder: the loose chart's files, one package, a subfolder, or nothing.</summary>
        public static (List<(string Id, string Name)> Files, string Subfolder) Choose(List<(string Id, string Name, bool IsFolder)> entries, string title)
        {
            var files = entries.Where(e => !e.IsFolder).ToList();
            var folders = entries.Where(e => e.IsFolder).ToList();

            if (files.Any(f => ChartFileNames.Contains(f.Name)))
                return (files.Select(f => (f.Id, f.Name)).ToList(), null); // a loose chart: all of it

            // Archives, .sng files and CONs (CON files usually have no extension).
            var packages = files.Where(f => PackageExtensions.Contains(Path.GetExtension(f.Name)) || Path.GetExtension(f.Name).Length == 0).ToList();
            if (packages.Count == 1 && folders.Count == 0) return (new List<(string, string)> { (packages[0].Id, packages[0].Name) }, null);

            string wanted = PreviewMatch.Key(title);
            if (wanted.Length > 0)
            {
                var named = packages.Where(p => PreviewMatch.Key(Path.GetFileNameWithoutExtension(p.Name)).Contains(wanted)).ToList();
                if (named.Count == 1) return (new List<(string, string)> { (named[0].Id, named[0].Name) }, null);
                var folder = folders.Where(f => PreviewMatch.Key(f.Name).Contains(wanted)).ToList();
                if (folder.Count == 1) return (null, folder[0].Id);
            }
            if (files.Count == 0 && folders.Count == 1) return (null, folders[0].Id); // a wrapper folder
            return (null, null);
        }

        private async Task DriveFolderAsync(string id, string title, string destination, IProgress<(long, long?)> progress, CancellationToken cancel)
        {
            for (int depth = 0; depth <= MaxDepth; depth++)
            {
                string html = await GetPageAsync($"https://drive.google.com/embeddedfolderview?id={Uri.EscapeDataString(id)}", cancel).ConfigureAwait(false);
                if (html == null) throw new IOException("This Google Drive folder isn't shared publicly.");
                var (files, subfolder) = Choose(ParseFolder(html), title);

                if (subfolder != null)
                {
                    id = subfolder;
                    continue;
                }
                if (files == null || files.Count == 0)
                    throw new ExternalFileException($"https://drive.google.com/drive/folders/{id}"); // several songs: let the player pick
                if (files.Count > MaxFolderFiles) throw new IOException("This Google Drive folder holds too many files to be one chart.");

                if (files.Count == 1 && !ChartFileNames.Contains(files[0].Name))
                {
                    await DriveFileAsync(files[0].Id, destination, progress, 0, cancel).ConfigureAwait(false);
                    return;
                }
                await LooseChartAsync(files, destination, progress, cancel).ConfigureAwait(false);
                return;
            }
            throw new ExternalFileException($"https://drive.google.com/drive/folders/{id}");
        }

        /// <summary>A loose chart's files, fetched one by one into a temporary folder, then stored in a zip at <paramref name="destination"/>.</summary>
        private async Task LooseChartAsync(List<(string Id, string Name)> files, string destination, IProgress<(long, long?)> progress, CancellationToken cancel)
        {
            string folder = destination + ".files";
            Directory.CreateDirectory(folder);
            try
            {
                long total = 0;
                foreach (var (fileId, name) in files)
                {
                    string safe = string.Join("_", name.Split(Path.GetInvalidFileNameChars()));
                    if (safe.Length == 0 || safe == "." || safe == "..") continue;
                    total += await DriveFileAsync(fileId, Path.Combine(folder, safe), progress, total, cancel).ConfigureAwait(false);
                }

                // Stored, not compressed: the audio is compressed already, and the installer unpacks it at once.
                using (var output = File.Create(destination))
                using (var writer = WriterFactory.OpenWriter(output, ArchiveType.Zip, new WriterOptions(CompressionType.None)))
                {
                    foreach (var path in Directory.GetFiles(folder))
                        using (var input = File.OpenRead(path))
                            writer.Write(Path.GetFileName(path), input, (DateTime?) null);
                }
            }
            finally
            {
                try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        // ------------------------------------------------------------ HTTP

        private async Task FetchAsync(string url, string destination, IProgress<(long, long?)> progress, long before, CancellationToken cancel, string hostName)
        {
            var (_, page) = await TryFetchAsync(url, destination, progress, before, cancel).ConfigureAwait(false);
            if (page != null) throw new IOException($"{hostName} sent a web page instead of the file. The link may be dead.");
        }

        /// <returns>Bytes written, or the web page that came instead of a file.</returns>
        private async Task<(long Written, string Page)> TryFetchAsync(string url, string destination, IProgress<(long, long?)> progress, long before, CancellationToken cancel)
        {
            using (var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false))
            {
                string type = response.Content.Headers.ContentType?.MediaType ?? "";
                if (type.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
                    return (0, await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                if (!response.IsSuccessStatusCode)
                    throw new IOException($"The file host answered HTTP {(int) response.StatusCode} {response.ReasonPhrase}.");

                long? total = response.Content.Headers.ContentLength;
                long written = 0;
                using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var output = File.Create(destination))
                {
                    var buffer = new byte[81920];
                    int read;
                    while ((read = await input.ReadAsync(buffer, 0, buffer.Length, cancel).ConfigureAwait(false)) > 0)
                    {
                        await output.WriteAsync(buffer, 0, read, cancel).ConfigureAwait(false);
                        written += read;
                        progress?.Report((before + written, before == 0 ? total : null));
                    }
                }
                return (written, null);
            }
        }

        private async Task<string> GetPageAsync(string url, CancellationToken cancel)
        {
            using (var response = await _http.GetAsync(url, cancel).ConfigureAwait(false))
            {
                if (!response.IsSuccessStatusCode) return null;
                return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
        }

        public void Dispose() => _http.Dispose();
    }
}
