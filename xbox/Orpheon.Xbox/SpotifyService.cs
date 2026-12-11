// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;

namespace Orpheon.Xbox
{
    /// <summary>Spotify Web API client using the signed-in Web Player access token (like Revera :api-spotify).</summary>
    internal static class SpotifyService
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };

        private static async Task<JsonObject> GetAsync(string url, CancellationToken token)
        {
            var tok = Session.SpotifyToken;
            if (string.IsNullOrWhiteSpace(tok))
                return null;
            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tok);
                using (var resp = await Http.SendAsync(req, token).ConfigureAwait(false))
                {
                    if (!resp.IsSuccessStatusCode)
                        return null;
                    var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    return JsonObject.Parse(body);
                }
            }
        }

        public static async Task<string> GetDisplayNameAsync(CancellationToken token)
        {
            var root = await GetAsync("https://api.spotify.com/v1/me", token).ConfigureAwait(false);
            return root?.GetNamedString("display_name", "") ?? "";
        }

        public static async Task<IReadOnlyList<CatalogItem>> GetLikedTracksAsync(CancellationToken token)
        {
            var root = await GetAsync("https://api.spotify.com/v1/me/tracks?limit=50", token).ConfigureAwait(false);
            var list = new List<CatalogItem>();
            if (root == null || !root.ContainsKey("items") || root["items"].ValueType != JsonValueType.Array)
                return list;
            foreach (var entry in root["items"].GetArray())
            {
                if (entry.ValueType != JsonValueType.Object)
                    continue;
                var track = entry.GetObject().GetNamedObject("track", null);
                var item = ParseTrack(track);
                if (item != null)
                    list.Add(item);
            }
            return list;
        }

        public static async Task<IReadOnlyList<PlaylistInfo>> GetPlaylistsAsync(CancellationToken token)
        {
            var root = await GetAsync("https://api.spotify.com/v1/me/playlists?limit=50", token).ConfigureAwait(false);
            var list = new List<PlaylistInfo>();
            if (root == null || !root.ContainsKey("items") || root["items"].ValueType != JsonValueType.Array)
                return list;
            foreach (var entry in root["items"].GetArray())
            {
                if (entry.ValueType != JsonValueType.Object)
                    continue;
                var o = entry.GetObject();
                var id = o.GetNamedString("id", "");
                var name = o.GetNamedString("name", "");
                if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(name))
                    list.Add(new PlaylistInfo { Id = "spotify:" + id, Name = name });
            }
            return list;
        }

        public static async Task<IReadOnlyList<CatalogItem>> GetPlaylistTracksAsync(string spotifyPlaylistId, CancellationToken token)
        {
            var id = spotifyPlaylistId.StartsWith("spotify:", StringComparison.Ordinal)
                ? spotifyPlaylistId.Substring("spotify:".Length)
                : spotifyPlaylistId;
            var root = await GetAsync($"https://api.spotify.com/v1/playlists/{Uri.EscapeDataString(id)}/tracks?limit=50", token).ConfigureAwait(false);
            var list = new List<CatalogItem>();
            if (root == null || !root.ContainsKey("items") || root["items"].ValueType != JsonValueType.Array)
                return list;
            foreach (var entry in root["items"].GetArray())
            {
                if (entry.ValueType != JsonValueType.Object)
                    continue;
                var track = entry.GetObject().GetNamedObject("track", null);
                var item = ParseTrack(track);
                if (item != null)
                    list.Add(item);
            }
            return list;
        }

        public static async Task<IReadOnlyList<CatalogItem>> GetSavedAlbumsAsync(CancellationToken token)
        {
            var root = await GetAsync("https://api.spotify.com/v1/me/albums?limit=50", token).ConfigureAwait(false);
            var list = new List<CatalogItem>();
            if (root == null || !root.ContainsKey("items") || root["items"].ValueType != JsonValueType.Array)
                return list;
            foreach (var entry in root["items"].GetArray())
            {
                if (entry.ValueType != JsonValueType.Object)
                    continue;
                var album = entry.GetObject().GetNamedObject("album", null);
                if (album == null)
                    continue;
                var id = album.GetNamedString("id", "");
                var title = album.GetNamedString("name", "");
                var artist = FirstArtist(album);
                var cover = FirstImage(album);
                if (!string.IsNullOrWhiteSpace(title))
                    list.Add(new CatalogItem("album", "spotify:" + id, title, artist, cover));
            }
            return list;
        }

        public static async Task<IReadOnlyList<CatalogItem>> GetFollowedArtistsAsync(CancellationToken token)
        {
            var root = await GetAsync("https://api.spotify.com/v1/me/following?type=artist&limit=50", token).ConfigureAwait(false);
            var artistsObj = root?.GetNamedObject("artists", null);
            var list = new List<CatalogItem>();
            if (artistsObj == null || !artistsObj.ContainsKey("items") || artistsObj["items"].ValueType != JsonValueType.Array)
                return list;
            foreach (var entry in artistsObj["items"].GetArray())
            {
                if (entry.ValueType != JsonValueType.Object)
                    continue;
                var a = entry.GetObject();
                var id = a.GetNamedString("id", "");
                var name = a.GetNamedString("name", "");
                var cover = FirstImage(a);
                if (!string.IsNullOrWhiteSpace(name))
                    list.Add(new CatalogItem("artist", "spotify:" + id, name, "Artist", cover));
            }
            return list;
        }

        public static async Task<IReadOnlyList<CatalogItem>> GetRecentlyPlayedAsync(CancellationToken token)
        {
            var root = await GetAsync("https://api.spotify.com/v1/me/player/recently-played?limit=30", token).ConfigureAwait(false);
            var list = new List<CatalogItem>();
            if (root == null || !root.ContainsKey("items") || root["items"].ValueType != JsonValueType.Array)
                return list;
            foreach (var entry in root["items"].GetArray())
            {
                if (entry.ValueType != JsonValueType.Object)
                    continue;
                var track = entry.GetObject().GetNamedObject("track", null);
                var item = ParseTrack(track);
                if (item != null)
                    list.Add(item);
            }
            return list;
        }

        private static CatalogItem ParseTrack(JsonObject track)
        {
            if (track == null)
                return null;
            var id = track.GetNamedString("id", "");
            var title = track.GetNamedString("name", "");
            if (string.IsNullOrWhiteSpace(title))
                return null;
            var artist = FirstArtist(track);
            var album = track.GetNamedObject("album", null);
            var albumTitle = album?.GetNamedString("name", "") ?? "";
            var cover = FirstImage(album);
            var preview = track.GetNamedString("preview_url", "");
            var durationSec = (int)(track.GetNamedNumber("duration_ms", 0) / 1000.0);
            return new CatalogItem("track", id, title, artist, cover, preview, durationSec, albumTitle);
        }

        private static string FirstArtist(JsonObject obj)
        {
            if (obj == null || !obj.ContainsKey("artists") || obj["artists"].ValueType != JsonValueType.Array)
                return "";
            var names = new List<string>();
            foreach (var a in obj["artists"].GetArray())
            {
                if (a.ValueType == JsonValueType.Object)
                {
                    var n = a.GetObject().GetNamedString("name", "");
                    if (!string.IsNullOrWhiteSpace(n))
                        names.Add(n);
                }
            }
            return string.Join(", ", names);
        }

        private static string FirstImage(JsonObject obj)
        {
            if (obj == null || !obj.ContainsKey("images") || obj["images"].ValueType != JsonValueType.Array)
                return "";
            foreach (var img in obj["images"].GetArray())
            {
                if (img.ValueType == JsonValueType.Object)
                {
                    var url = img.GetObject().GetNamedString("url", "");
                    if (!string.IsNullOrWhiteSpace(url))
                        return url;
                }
            }
            return "";
        }
    }
}
