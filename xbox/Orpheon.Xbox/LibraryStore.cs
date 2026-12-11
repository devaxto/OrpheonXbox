// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Windows.Data.Json;
using Windows.Storage;

namespace Orpheon.Xbox
{
    /// <summary>Persistent library: Liked Songs, Playlists, Saved Albums, Followed Artists, Recently Played.</summary>
    internal static class LibraryStore
    {
        private static readonly object Sync = new object();
        private static string FilePath => Path.Combine(ApplicationData.Current.LocalFolder.Path, "library.json");

        private static List<CatalogItem> liked = new List<CatalogItem>();
        private static List<CatalogItem> albums = new List<CatalogItem>();
        private static List<CatalogItem> artists = new List<CatalogItem>();
        private static List<CatalogItem> history = new List<CatalogItem>();
        private static List<PlaylistInfo> playlists = new List<PlaylistInfo>();
        private static bool loaded;

        private static void EnsureLoaded()
        {
            if (loaded)
                return;
            loaded = true;
            try
            {
                if (!File.Exists(FilePath))
                    return;
                var root = JsonObject.Parse(File.ReadAllText(FilePath, Encoding.UTF8));
                liked = ReadItems(root, "liked");
                albums = ReadItems(root, "albums");
                artists = ReadItems(root, "artists");
                history = ReadItems(root, "history");
                playlists = ReadPlaylists(root);
            }
            catch
            {
                // Ignore corrupt file and start fresh.
            }
        }

        private static void Save()
        {
            var root = new JsonObject();
            root["liked"] = WriteItems(liked);
            root["albums"] = WriteItems(albums);
            root["artists"] = WriteItems(artists);
            root["history"] = WriteItems(history);
            var plArr = new JsonArray();
            foreach (var pl in playlists)
            {
                var o = new JsonObject();
                o["id"] = JsonValue.CreateStringValue(pl.Id ?? "");
                o["name"] = JsonValue.CreateStringValue(pl.Name ?? "Playlist");
                var tr = new JsonArray();
                foreach (var t in pl.Tracks)
                    tr.Add(t.ToJson());
                o["tracks"] = tr;
                plArr.Add(o);
            }
            root["playlists"] = plArr;
            File.WriteAllText(FilePath, root.Stringify(), Encoding.UTF8);
        }

        private static List<CatalogItem> ReadItems(JsonObject root, string key)
        {
            var list = new List<CatalogItem>();
            if (!root.ContainsKey(key) || root[key].ValueType != JsonValueType.Array)
                return list;
            foreach (var v in root[key].GetArray())
            {
                if (v.ValueType == JsonValueType.Object)
                {
                    var item = CatalogItem.FromJson(v.GetObject());
                    if (item != null && !string.IsNullOrWhiteSpace(item.Title))
                        list.Add(item);
                }
            }
            return list;
        }

        private static JsonArray WriteItems(List<CatalogItem> items)
        {
            var arr = new JsonArray();
            foreach (var item in items)
                arr.Add(item.ToJson());
            return arr;
        }

        private static List<PlaylistInfo> ReadPlaylists(JsonObject root)
        {
            var list = new List<PlaylistInfo>();
            if (!root.ContainsKey("playlists") || root["playlists"].ValueType != JsonValueType.Array)
                return list;
            foreach (var v in root["playlists"].GetArray())
            {
                if (v.ValueType != JsonValueType.Object)
                    continue;
                var o = v.GetObject();
                var pl = new PlaylistInfo
                {
                    Id = o.GetNamedString("id", Guid.NewGuid().ToString("N")),
                    Name = o.GetNamedString("name", "Playlist"),
                    Tracks = ReadItems(o, "tracks")
                };
                list.Add(pl);
            }
            return list;
        }

        public static IReadOnlyList<CatalogItem> GetLiked()
        {
            lock (Sync) { EnsureLoaded(); return liked.ToList(); }
        }

        public static bool IsLiked(CatalogItem item)
        {
            if (item == null) return false;
            lock (Sync)
            {
                EnsureLoaded();
                return liked.Any(x => SameItem(x, item));
            }
        }

        public static bool ToggleLike(CatalogItem item)
        {
            if (item == null) return false;
            lock (Sync)
            {
                EnsureLoaded();
                var idx = liked.FindIndex(x => SameItem(x, item));
                bool nowLiked;
                if (idx >= 0)
                {
                    liked.RemoveAt(idx);
                    nowLiked = false;
                }
                else
                {
                    liked.Insert(0, item);
                    nowLiked = true;
                }
                Save();
                return nowLiked;
            }
        }

        public static IReadOnlyList<CatalogItem> GetSavedAlbums()
        {
            lock (Sync) { EnsureLoaded(); return albums.ToList(); }
        }

        public static bool IsAlbumSaved(CatalogItem item)
        {
            if (item == null) return false;
            lock (Sync) { EnsureLoaded(); return albums.Any(x => SameItem(x, item)); }
        }

        public static bool ToggleSaveAlbum(CatalogItem item)
        {
            if (item == null) return false;
            lock (Sync)
            {
                EnsureLoaded();
                var idx = albums.FindIndex(x => SameItem(x, item));
                bool saved;
                if (idx >= 0) { albums.RemoveAt(idx); saved = false; }
                else { albums.Insert(0, item); saved = true; }
                Save();
                return saved;
            }
        }

        public static IReadOnlyList<CatalogItem> GetFollowedArtists()
        {
            lock (Sync) { EnsureLoaded(); return artists.ToList(); }
        }

        public static bool IsArtistFollowed(CatalogItem item)
        {
            if (item == null) return false;
            lock (Sync) { EnsureLoaded(); return artists.Any(x => SameItem(x, item)); }
        }

        public static bool ToggleFollowArtist(CatalogItem item)
        {
            if (item == null) return false;
            lock (Sync)
            {
                EnsureLoaded();
                var idx = artists.FindIndex(x => SameItem(x, item));
                bool followed;
                if (idx >= 0) { artists.RemoveAt(idx); followed = false; }
                else { artists.Insert(0, item); followed = true; }
                Save();
                return followed;
            }
        }

        public static IReadOnlyList<CatalogItem> GetHistory()
        {
            lock (Sync) { EnsureLoaded(); return history.ToList(); }
        }

        public static void RecordPlayed(CatalogItem item)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Title))
                return;
            lock (Sync)
            {
                EnsureLoaded();
                history.RemoveAll(x => SameItem(x, item));
                history.Insert(0, item);
                if (history.Count > 50)
                    history.RemoveRange(50, history.Count - 50);
                Save();
            }
        }

        public static IReadOnlyList<PlaylistInfo> GetPlaylists()
        {
            lock (Sync) { EnsureLoaded(); return playlists.ToList(); }
        }

        public static PlaylistInfo CreatePlaylist(string name)
        {
            lock (Sync)
            {
                EnsureLoaded();
                var pl = new PlaylistInfo
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Name = string.IsNullOrWhiteSpace(name) ? "New Playlist" : name.Trim()
                };
                playlists.Insert(0, pl);
                Save();
                return pl;
            }
        }

        public static void AddToPlaylist(string playlistId, CatalogItem item)
        {
            if (item == null || string.IsNullOrWhiteSpace(playlistId))
                return;
            lock (Sync)
            {
                EnsureLoaded();
                var pl = playlists.FirstOrDefault(p => p.Id == playlistId);
                if (pl == null)
                    return;
                if (!pl.Tracks.Any(x => SameItem(x, item)))
                    pl.Tracks.Add(item);
                Save();
            }
        }

        public static void DeletePlaylist(string playlistId)
        {
            lock (Sync)
            {
                EnsureLoaded();
                playlists.RemoveAll(p => p.Id == playlistId);
                Save();
            }
        }

        private static bool SameItem(CatalogItem a, CatalogItem b) =>
            string.Equals(a.Kind, b.Kind, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(a.Id, b.Id, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
    }
}
