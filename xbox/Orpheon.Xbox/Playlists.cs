// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Storage;

namespace Orpheon.Xbox
{
    internal sealed class Playlists
    {
        private readonly ApplicationDataContainer storage = ApplicationData.Current.LocalSettings
            .CreateContainer("Playlists", ApplicationDataCreateDisposition.Always);

        public IReadOnlyList<string> Names()
        {
            return storage.Containers.Values
                .Select(container => container.Values.TryGetValue("Name", out var value) ? value as string : null)
                .Where(name => !string.IsNullOrEmpty(name))
                .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
        }

        public IReadOnlyList<AudioEntry> Read(string name)
        {
            var list = Find(name);
            return list == null ? Array.Empty<AudioEntry>() : Entries(list)
                .OrderBy(row => row.Key, StringComparer.Ordinal)
                .Select(row => row.Entry)
                .ToArray();
        }

        public void Add(string name, AudioEntry entry)
        {
            name = name.Trim();
            var list = Find(name);
            if (list == null)
            {
                list = storage.CreateContainer(Guid.NewGuid().ToString("N"), ApplicationDataCreateDisposition.Always);
                list.Values["Name"] = name;
            }

            var entries = Entries(list).ToArray();
            if (entries.Any(row => row.Entry.Stream == entry.Stream))
                return;

            var next = entries.Select(row => long.Parse(row.Key, System.Globalization.CultureInfo.InvariantCulture))
                .DefaultIfEmpty(0).Max() + 1;
            var key = next.ToString("D18", System.Globalization.CultureInfo.InvariantCulture);
            list.Values[key] = new ApplicationDataCompositeValue
            {
                ["Title"] = entry.Name,
                ["Url"] = entry.Stream.AbsoluteUri
            };
        }

        public bool Contains(string name, Uri stream)
        {
            var list = Find(name);
            return list != null && Entries(list).Any(row => row.Entry.Stream == stream);
        }

        public void Remove(string name, Uri stream)
        {
            var list = Find(name);
            var row = list == null ? null : Entries(list).FirstOrDefault(candidate => candidate.Entry.Stream == stream);
            if (row != null)
                list.Values.Remove(row.Key);
        }

        private ApplicationDataContainer Find(string name)
        {
            return storage.Containers.Values.FirstOrDefault(container =>
                container.Values.TryGetValue("Name", out var value) && value is string candidate
                && StringComparer.CurrentCultureIgnoreCase.Equals(candidate, name));
        }

        private static IEnumerable<StoredEntry> Entries(ApplicationDataContainer list)
        {
            foreach (var pair in list.Values)
            {
                if (pair.Value is ApplicationDataCompositeValue value
                    && long.TryParse(pair.Key, out _)
                    && value.TryGetValue("Title", out var title) && title is string name
                    && value.TryGetValue("Url", out var url) && url is string address
                    && RadioDirectory.TryReadStream(address, out var stream))
                    yield return new StoredEntry(pair.Key, new AudioEntry(name, stream.Host, stream));
            }
        }

        private sealed class StoredEntry
        {
            public StoredEntry(string key, AudioEntry entry)
            {
                Key = key;
                Entry = entry;
            }

            public string Key { get; }
            public AudioEntry Entry { get; }
        }
    }
}
