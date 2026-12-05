// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;

namespace Orpheon.Xbox
{
    internal static class TrackCatalog
    {
        private static readonly HttpClient Client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

        public static async Task<IReadOnlyList<AudioEntry>> SearchAsync(string query, CancellationToken token)
        {
            var results = new List<AudioEntry>();
            if (string.IsNullOrWhiteSpace(query))
                return results;

            var uri = "https://api.deezer.com/search/track?limit=30&q=" + Uri.EscapeDataString(query.Trim());
            using (var response = await Client.GetAsync(uri, token))
            {
                response.EnsureSuccessStatusCode();
                var body = await response.Content.ReadAsStringAsync();
                if (!JsonObject.TryParse(body, out var document)
                    || !document.TryGetValue("data", out var data) || data.ValueType != JsonValueType.Array)
                    throw new HttpRequestException("The catalog returned an invalid response.");

                foreach (var value in data.GetArray())
                {
                    if (value.ValueType != JsonValueType.Object)
                        continue;

                    var song = value.GetObject();
                    var title = RadioDirectory.ReadText(song, "title").Trim();
                    if (title.Length == 0
                        || !RadioDirectory.TryReadStream(RadioDirectory.ReadText(song, "preview"), out var preview))
                        continue;

                    var artist = song.TryGetValue("artist", out var artistValue) && artistValue.ValueType == JsonValueType.Object
                        ? RadioDirectory.ReadText(artistValue.GetObject(), "name")
                        : "";
                    var album = song.TryGetValue("album", out var albumValue) && albumValue.ValueType == JsonValueType.Object
                        ? RadioDirectory.ReadText(albumValue.GetObject(), "title")
                        : "";
                    var details = artist.Length == 0 ? "Deezer preview" : artist + " · Deezer preview";
                    var duration = song.TryGetValue("duration", out var seconds) && seconds.ValueType == JsonValueType.Number
                        ? seconds.GetNumber()
                        : 0;
                    if (duration < 0 || duration > int.MaxValue)
                        duration = 0;
                    results.Add(new AudioEntry(title, details, preview, isPreview: true, artist: artist,
                        durationSeconds: (int)duration, album: album));
                }
            }

            return results;
        }
    }
}
