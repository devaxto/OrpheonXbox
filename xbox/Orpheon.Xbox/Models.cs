// SPDX-License-Identifier: GPL-3.0-only
using System;

namespace Orpheon.Xbox
{
    internal enum ShellTab { Home, Library, Search, Extensions, NowPlaying }

    internal sealed class CatalogItem
    {
        public CatalogItem(string kind, string id, string title, string subtitle, string coverUrl = "",
            string previewUrl = "", int durationSeconds = 0, string album = "")
        {
            Kind = kind;
            Id = id;
            Title = title;
            Subtitle = subtitle;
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
        public string Details => string.IsNullOrWhiteSpace(Subtitle) ? Kind : Subtitle;
        public Uri Stream => string.IsNullOrWhiteSpace(PreviewUrl) ? null : new Uri(PreviewUrl);
        public bool HasPreview => Stream != null;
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
        public string Line => Enabled ? Detail : Detail + " · off";
    }
}
