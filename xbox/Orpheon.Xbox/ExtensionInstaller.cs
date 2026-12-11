// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;

namespace Orpheon.Xbox
{
    /// <summary>Installs Orpheon JS extensions directly from GitHub repositories (releases or archive).</summary>
    internal static class ExtensionInstaller
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };

        public static async Task<(bool ok, string message, string id)> InstallFromGitHubAsync(string repoInput, CancellationToken token)
        {
            var repo = ParseGitHubRepo(repoInput);
            if (repo == null)
                return (false, "Enter owner/repo (e.g. kota-zo/myspoti-extensions) or a GitHub URL.", null);

            byte[] zipBytes = await TryDownloadAsync($"https://github.com/{repo}/releases/latest/download/extension.zip", token).ConfigureAwait(false);
            if (zipBytes == null)
                zipBytes = await TryDownloadAsync($"https://codeload.github.com/{repo}/zip/HEAD", token).ConfigureAwait(false);
            if (zipBytes == null || zipBytes.Length == 0)
                return (false, $"Could not download extension from github.com/{repo}.", null);

            var normalized = NormalizeExtensionZip(zipBytes, out var id, out var name);
            if (normalized == null || string.IsNullOrWhiteSpace(id))
                return (false, "No valid manifest.json found in the repository.", null);

            ExtensionRegistry.InstallZip(id, normalized, repo);
            return (true, $"Installed {name ?? id} ({id}).", id);
        }

        private static string ParseGitHubRepo(string input)
        {
            var s = (input ?? "").Trim().TrimEnd('/');
            if (string.IsNullOrWhiteSpace(s))
                return null;
            if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                s = s.Substring("https://".Length);
            else if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                s = s.Substring("http://".Length);
            if (s.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
                s = s.Substring(4);
            if (s.StartsWith("github.com/", StringComparison.OrdinalIgnoreCase))
                s = s.Substring("github.com/".Length);
            var parts = s.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
                return null;
            var owner = parts[0];
            var name = parts[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase)
                ? parts[1].Substring(0, parts[1].Length - 4)
                : parts[1];
            if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(name))
                return null;
            return owner + "/" + name;
        }

        private static async Task<byte[]> TryDownloadAsync(string url, CancellationToken token)
        {
            try
            {
                using (var resp = await Http.GetAsync(url, token).ConfigureAwait(false))
                {
                    if (!resp.IsSuccessStatusCode)
                        return null;
                    return await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                }
            }
            catch
            {
                return null;
            }
        }

        private static byte[] NormalizeExtensionZip(byte[] rawZip, out string id, out string name)
        {
            id = null;
            name = null;
            using (var ms = new MemoryStream(rawZip))
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Read))
            {
                var manifestEntry = zip.Entries
                    .Where(e => e.Name.Equals("manifest.json", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(e => e.FullName.Count(c => c == '/'))
                    .FirstOrDefault();
                if (manifestEntry == null)
                    return null;

                string manifestText;
                using (var reader = new StreamReader(manifestEntry.Open()))
                    manifestText = reader.ReadToEnd();
                var manifestObj = JsonObject.Parse(manifestText);
                id = manifestObj.GetNamedString("id", "");
                name = manifestObj.GetNamedString("name", id);
                if (string.IsNullOrWhiteSpace(id))
                    return null;

                var idx = manifestEntry.FullName.LastIndexOf('/');
                var prefix = idx >= 0 ? manifestEntry.FullName.Substring(0, idx + 1) : "";

                using (var outStream = new MemoryStream())
                {
                    using (var outZip = new ZipArchive(outStream, ZipArchiveMode.Create, true))
                    {
                        foreach (var entry in zip.Entries)
                        {
                            if (string.IsNullOrEmpty(entry.Name))
                                continue;
                            if (!string.IsNullOrEmpty(prefix) && !entry.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                                continue;
                            var rel = entry.FullName.Substring(prefix.Length);
                            if (string.IsNullOrWhiteSpace(rel))
                                continue;
                            var dest = outZip.CreateEntry(rel);
                            using (var src = entry.Open())
                            using (var dst = dest.Open())
                                src.CopyTo(dst);
                        }
                    }
                    return outStream.ToArray();
                }
            }
        }
    }
}
