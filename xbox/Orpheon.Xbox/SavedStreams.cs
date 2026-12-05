// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using Windows.Storage;

namespace Orpheon.Xbox
{
    internal sealed class SavedStreams
    {
        private readonly ApplicationDataContainer storage = ApplicationData.Current.LocalSettings
            .CreateContainer("SavedStreams", ApplicationDataCreateDisposition.Always);

        public IReadOnlyList<AudioEntry> ReadAll()
        {
            var entries = new List<AudioEntry>();
            foreach (var value in storage.Values.Values)
            {
                if (value is ApplicationDataCompositeValue row
                    && row.TryGetValue("Name", out var name) && name is string title
                    && row.TryGetValue("Url", out var url) && url is string address
                    && RadioDirectory.TryReadStream(address, out var stream))
                    entries.Add(new AudioEntry(title, stream.Host, stream));
            }
            entries.Sort((left, right) => StringComparer.CurrentCultureIgnoreCase.Compare(left.Name, right.Name));
            return entries;
        }

        public bool Contains(Uri uri)
        {
            return FindKey(uri) != null;
        }

        public void Toggle(AudioEntry entry)
        {
            var key = FindKey(entry.Stream);
            if (key == null)
            {
                storage.Values[Guid.NewGuid().ToString("N")] = new ApplicationDataCompositeValue
                {
                    ["Name"] = entry.Name,
                    ["Url"] = entry.Stream.AbsoluteUri
                };
            }
            else
            {
                storage.Values.Remove(key);
            }
        }

        private string FindKey(Uri uri)
        {
            foreach (var pair in storage.Values)
            {
                if (pair.Value is ApplicationDataCompositeValue row
                    && row.TryGetValue("Url", out var url) && url is string address
                    && RadioDirectory.TryReadStream(address, out var saved) && saved == uri)
                    return pair.Key;
            }
            return null;
        }
    }
}
