// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;

namespace Orpheon.Xbox
{
    /// <summary>Public catalog metadata (Deezer), same sources Android TV search uses via MetadataApi.</summary>
    internal static class CatalogService
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };

        public static async Task<IReadOnlyList<CatalogItem>> SearchAsync(string query, CancellationToken token)
        {
            var q = (query ?? "").Trim();
            if (q.Length == 0)
                return Array.Empty<CatalogItem>();

            var url = "https://api.deezer.com/search?q=" + Uri.EscapeDataString(q) + "&limit=40";
            using (var response = await Http.GetAsync(url, token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                return ParseSearch(body);
            }
        }

        public static async Task<IReadOnlyList<CatalogItem>> ChartAsync(CancellationToken token)
        {
            using (var response = await Http.GetAsync("https://api.deezer.com/chart/0/tracks?limit=24", token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                return ParseSearch(body);
            }
        }

        public static async Task<IReadOnlyList<CatalogItem>> AlbumTracksAsync(string albumId, CancellationToken token)
        {
            var url = "https://api.deezer.com/album/" + Uri.EscapeDataString(albumId) + "/tracks?limit=100";
            using (var response = await Http.GetAsync(url, token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                return ParseSearch(body);
            }
        }

        public static async Task<IReadOnlyList<CatalogItem>> ArtistTopAsync(string artistId, CancellationToken token)
        {
            var url = "https://api.deezer.com/artist/" + Uri.EscapeDataString(artistId) + "/top?limit=20";
            using (var response = await Http.GetAsync(url, token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                return ParseSearch(body);
            }
        }

        private static IReadOnlyList<CatalogItem> ParseSearch(string body)
        {
            var root = JsonObject.Parse(body);
            if (!root.ContainsKey("data") || root["data"].ValueType != JsonValueType.Array)
                return Array.Empty<CatalogItem>();

            var list = new List<CatalogItem>();
            foreach (var value in root["data"].GetArray())
            {
                if (value.ValueType != JsonValueType.Object)
                    continue;
                var o = value.GetObject();
                var type = o.GetNamedString("type", "track");
                if (type == "track" || !o.ContainsKey("type"))
                {
                    var id = o.GetNamedNumber("id", 0).ToString("0");
                    var title = o.GetNamedString("title", "");
                    var artist = o.GetNamedObject("artist", null)?.GetNamedString("name", "") ?? "";
                    var album = o.GetNamedObject("album", null);
                    var albumTitle = album?.GetNamedString("title", "") ?? "";
                    var cover = album?.GetNamedString("cover_medium", "")
                        ?? album?.GetNamedString("cover", "")
                        ?? "";
                    var preview = o.GetNamedString("preview", "");
                    var duration = (int)o.GetNamedNumber("duration", 0);
                    if (string.IsNullOrWhiteSpace(title))
                        continue;
                    list.Add(new CatalogItem("track", id, title, artist, cover, preview, duration, albumTitle));
                }
                else if (type == "album")
                {
                    var id = o.GetNamedNumber("id", 0).ToString("0");
                    var title = o.GetNamedString("title", "");
                    var artist = o.GetNamedObject("artist", null)?.GetNamedString("name", "") ?? "";
                    var cover = o.GetNamedString("cover_medium", "") ?? o.GetNamedString("cover", "");
                    if (!string.IsNullOrWhiteSpace(title))
                        list.Add(new CatalogItem("album", id, title, artist, cover));
                }
                else if (type == "artist")
                {
                    var id = o.GetNamedNumber("id", 0).ToString("0");
                    var title = o.GetNamedString("name", "");
                    var cover = o.GetNamedString("picture_medium", "") ?? o.GetNamedString("picture", "");
                    if (!string.IsNullOrWhiteSpace(title))
                        list.Add(new CatalogItem("artist", id, title, "Artist", cover));
                }
            }
            return list;
        }
    }
}
