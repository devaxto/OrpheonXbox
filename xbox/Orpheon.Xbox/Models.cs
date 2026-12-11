// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using Windows.Data.Json;

namespace Orpheon.Xbox
{
    internal enum ShellTab { Home, Library, Search, Extensions, NowPlaying }
    internal enum SearchFilter { All, Track, Album, Artist, Playlist }
    internal enum LibrarySection { Liked, Playlists, Albums, Artists, History }
    internal enum RepeatMode { Off, All, One }

    internal sealed class CatalogItem
    {
        public CatalogItem(string kind, string id, string title, string subtitle, string coverUrl = "",
            string previewUrl = "", int durationSeconds = 0, string album = "")
        {
            Kind = kind ?? "track";
            Id = id ?? "";
            Title = title ?? "";
            Subtitle = subtitle ?? "";
            CoverUrl = coverUrl ?? "";
            PreviewUrl = previewUrl ?? "";
            DurationSeconds = durationSeconds;
            Album = album ?? "";
        }

        public string Kind { get; }
        public string Id { get; }
        public string Title { get; }
        public string Subtitle { get; }
        public string CoverUrl { get; }
        public string PreviewUrl { get; }
        public int DurationSeconds { get; }
        public string Album { get; }

        public string Details
        {
            get
            {
                if (Kind == "track")
                {
                    var dur = DurationLabel;
                    if (!string.IsNullOrWhiteSpace(Subtitle) && !string.IsNullOrWhiteSpace(dur))
                        return Subtitle + " · " + dur;
                    return string.IsNullOrWhiteSpace(Subtitle) ? dur : Subtitle;
                }
                if (Kind == "album")
                    return string.IsNullOrWhiteSpace(Subtitle) ? "Album" : "Album · " + Subtitle;
                if (Kind == "playlist")
                    return string.IsNullOrWhiteSpace(Subtitle) ? "Playlist" : "Playlist · " + Subtitle;
                return string.IsNullOrWhiteSpace(Subtitle) ? Kind : Subtitle;
            }
        }

        public string DurationLabel => DurationSeconds > 0
            ? $"{DurationSeconds / 60}:{DurationSeconds % 60:00}"
            : "";

        public Uri Stream => string.IsNullOrWhiteSpace(PreviewUrl) ? null : new Uri(PreviewUrl);
        public bool HasPreview => Stream != null;

        public JsonObject ToJson()
        {
            var o = new JsonObject();
            o["kind"] = JsonValue.CreateStringValue(Kind);
            o["id"] = JsonValue.CreateStringValue(Id);
            o["title"] = JsonValue.CreateStringValue(Title);
            o["subtitle"] = JsonValue.CreateStringValue(Subtitle);
            o["coverUrl"] = JsonValue.CreateStringValue(CoverUrl);
            o["previewUrl"] = JsonValue.CreateStringValue(PreviewUrl);
            o["durationSeconds"] = JsonValue.CreateNumberValue(DurationSeconds);
            o["album"] = JsonValue.CreateStringValue(Album);
            return o;
        }

        public static CatalogItem FromJson(JsonObject o)
        {
            if (o == null)
                return null;
            return new CatalogItem(
                o.GetNamedString("kind", "track"),
                o.GetNamedString("id", ""),
                o.GetNamedString("title", ""),
                o.GetNamedString("subtitle", ""),
                o.GetNamedString("coverUrl", ""),
                o.GetNamedString("previewUrl", ""),
                (int)o.GetNamedNumber("durationSeconds", 0),
                o.GetNamedString("album", ""));
        }
    }

    internal sealed class PlaylistInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public List<CatalogItem> Tracks { get; set; } = new List<CatalogItem>();
        public string TrackCountLabel => Tracks.Count == 1 ? "1 song" : $"{Tracks.Count} songs";
    }

    internal sealed class ExtensionInfo
    {
        public ExtensionInfo(string id, string name, bool enabled, string detail)
        {
            Id = id;
            Name = name;
            Enabled = enabled;
            Detail = detail;
        }

        public string Id { get; }
        public string Name { get; }
        public bool Enabled { get; }
        public string Detail { get; }
        public string Line => Enabled ? Detail : Detail + " · disabled";
        public string ToggleLabel => Enabled ? "Disable" : "Enable";
    }
}
