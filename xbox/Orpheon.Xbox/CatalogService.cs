// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;

namespace Orpheon.Xbox
{
    internal sealed class HomeFeed
    {
        public IReadOnlyList<CatalogItem> Tracks { get; set; } = Array.Empty<CatalogItem>();
        public IReadOnlyList<CatalogItem> Albums { get; set; } = Array.Empty<CatalogItem>();
        public IReadOnlyList<CatalogItem> Artists { get; set; } = Array.Empty<CatalogItem>();
        public IReadOnlyList<CatalogItem> Playlists { get; set; } = Array.Empty<CatalogItem>();
    }

    /// <summary>Public catalog metadata (Deezer), same sources Android TV search uses via MetadataApi.</summary>
    internal static class CatalogService
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };

        public static async Task<HomeFeed> LoadHomeAsync(CancellationToken token)
        {
            var tracksTask = GetListAsync("https://api.deezer.com/chart/0/tracks?limit=20", "track", token);
            var albumsTask = GetListAsync("https://api.deezer.com/chart/0/albums?limit=12", "album", token);
            var artistsTask = GetListAsync("https://api.deezer.com/chart/0/artists?limit=12", "artist", token);
            var playlistsTask = GetListAsync("https://api.deezer.com/chart/0/playlists?limit=12", "playlist", token);

            await Task.WhenAll(tracksTask, albumsTask, artistsTask, playlistsTask).ConfigureAwait(false);
            return new HomeFeed
            {
                Tracks = tracksTask.Result,
                Albums = albumsTask.Result,
                Artists = artistsTask.Result,
                Playlists = playlistsTask.Result
            };
        }

        public static async Task<IReadOnlyList<CatalogItem>> SearchAsync(string query, SearchFilter filter, CancellationToken token)
        {
            var q = Uri.EscapeDataString((query ?? "").Trim());
            if (q.Length == 0)
                return Array.Empty<CatalogItem>();

            switch (filter)
            {
                case SearchFilter.Track:
                    return await GetListAsync($"https://api.deezer.com/search/track?q={q}&limit=40", "track", token).ConfigureAwait(false);
                case SearchFilter.Album:
                    return await GetListAsync($"https://api.deezer.com/search/album?q={q}&limit=30", "album", token).ConfigureAwait(false);
                case SearchFilter.Artist:
                    return await GetListAsync($"https://api.deezer.com/search/artist?q={q}&limit=30", "artist", token).ConfigureAwait(false);
                case SearchFilter.Playlist:
                    return await GetListAsync($"https://api.deezer.com/search/playlist?q={q}&limit=30", "playlist", token).ConfigureAwait(false);
                default:
                    var tracksTask = GetListAsync($"https://api.deezer.com/search/track?q={q}&limit=20", "track", token);
                    var albumsTask = GetListAsync($"https://api.deezer.com/search/album?q={q}&limit=10", "album", token);
                    var artistsTask = GetListAsync($"https://api.deezer.com/search/artist?q={q}&limit=8", "artist", token);
                    await Task.WhenAll(tracksTask, albumsTask, artistsTask).ConfigureAwait(false);
                    var combined = new List<CatalogItem>();
                    combined.AddRange(tracksTask.Result.Take(12));
                    combined.AddRange(artistsTask.Result.Take(6));
                    combined.AddRange(albumsTask.Result.Take(8));
                    combined.AddRange(tracksTask.Result.Skip(12));
                    return combined;
            }
        }

        public static async Task<IReadOnlyList<CatalogItem>> AlbumTracksAsync(CatalogItem albumItem, CancellationToken token)
        {
            var url = "https://api.deezer.com/album/" + Uri.EscapeDataString(albumItem.Id) + "/tracks?limit=100";
            var tracks = await GetListAsync(url, "track", token, albumItem.CoverUrl, albumItem.Title).ConfigureAwait(false);
            return tracks;
        }

        public static async Task<IReadOnlyList<CatalogItem>> ArtistTopAsync(string artistId, CancellationToken token)
        {
            var topTask = GetListAsync("https://api.deezer.com/artist/" + Uri.EscapeDataString(artistId) + "/top?limit=25", "track", token);
            var albumsTask = GetListAsync("https://api.deezer.com/artist/" + Uri.EscapeDataString(artistId) + "/albums?limit=15", "album", token);
            await Task.WhenAll(topTask, albumsTask).ConfigureAwait(false);
            var list = new List<CatalogItem>(topTask.Result.Count + albumsTask.Result.Count);
            list.AddRange(topTask.Result);
            list.AddRange(albumsTask.Result);
            return list;
        }

        public static Task<IReadOnlyList<CatalogItem>> PlaylistTracksAsync(string playlistId, CancellationToken token)
        {
            var url = "https://api.deezer.com/playlist/" + Uri.EscapeDataString(playlistId) + "/tracks?limit=100";
            return GetListAsync(url, "track", token);
        }

        private static async Task<IReadOnlyList<CatalogItem>> GetListAsync(
            string url, string defaultKind, CancellationToken token, string fallbackCover = "", string fallbackAlbum = "")
        {
            using (var response = await Http.GetAsync(url, token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                return ParseList(body, defaultKind, fallbackCover, fallbackAlbum);
            }
        }

        private static IReadOnlyList<CatalogItem> ParseList(string body, string defaultKind, string fallbackCover, string fallbackAlbum)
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
                var type = o.GetNamedString("type", defaultKind);
                var id = o.GetNamedNumber("id", 0).ToString("0");
                if (type == "track")
                {
                    var title = o.GetNamedString("title", "");
                    if (string.IsNullOrWhiteSpace(title))
                        continue;
                    var artist = o.GetNamedObject("artist", null)?.GetNamedString("name", "") ?? "";
                    var album = o.GetNamedObject("album", null);
                    var albumTitle = album?.GetNamedString("title", "") ?? fallbackAlbum ?? "";
                    var cover = album?.GetNamedString("cover_big", "")
                        ?? album?.GetNamedString("cover_medium", "")
                        ?? album?.GetNamedString("cover", "")
                        ?? fallbackCover
                        ?? "";
                    var preview = o.GetNamedString("preview", "");
                    var duration = (int)o.GetNamedNumber("duration", 0);
                    list.Add(new CatalogItem("track", id, title, artist, cover, preview, duration, albumTitle));
                }
                else if (type == "album")
                {
                    var title = o.GetNamedString("title", "");
                    if (string.IsNullOrWhiteSpace(title))
                        continue;
                    var artist = o.GetNamedObject("artist", null)?.GetNamedString("name", "") ?? "";
                    var cover = o.GetNamedString("cover_big", "")
                        ?? o.GetNamedString("cover_medium", "")
                        ?? o.GetNamedString("cover", "");
                    list.Add(new CatalogItem("album", id, title, artist, cover));
                }
                else if (type == "artist")
                {
                    var title = o.GetNamedString("name", "");
                    if (string.IsNullOrWhiteSpace(title))
                        continue;
                    var cover = o.GetNamedString("picture_big", "")
                        ?? o.GetNamedString("picture_medium", "")
                        ?? o.GetNamedString("picture", "");
                    list.Add(new CatalogItem("artist", id, title, "Artist", cover));
                }
                else if (type == "playlist")
                {
                    var title = o.GetNamedString("title", "");
                    if (string.IsNullOrWhiteSpace(title))
                        continue;
                    var user = o.GetNamedObject("user", null)?.GetNamedString("name", "") ?? "Deezer";
                    var cover = o.GetNamedString("picture_big", "")
                        ?? o.GetNamedString("picture_medium", "")
                        ?? o.GetNamedString("picture", "");
                    list.Add(new CatalogItem("playlist", id, title, user, cover));
                }
            }
            return list;
        }
    }
}
