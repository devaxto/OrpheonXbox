// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;

namespace Orpheon.Xbox
{
    internal static class LyricsCatalog
    {
        private static readonly HttpClient Client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

        static LyricsCatalog()
        {
            Client.DefaultRequestHeaders.UserAgent.ParseAdd("Orpheon-Xbox/1.0 (https://github.com/devaxto/OrpheonXbox)");
        }

        public static async Task<JsonObject> FindAsync(string title, string artist, string album, TimeSpan duration, CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist) || duration <= TimeSpan.Zero)
                return null;

            const string root = "https://lrclib.net/api";
            var query = "?track_name=" + Uri.EscapeDataString(title)
                + "&artist_name=" + Uri.EscapeDataString(artist);
            var exact = root + "/get" + query + "&duration=" + Math.Round(duration.TotalSeconds).ToString(CultureInfo.InvariantCulture);
            if (!string.IsNullOrWhiteSpace(album))
                exact += "&album_name=" + Uri.EscapeDataString(album);

            var body = await ReadAsync(exact, token);
            if (body != null)
                return JsonObject.TryParse(body, out var lyrics) ? lyrics : null;

            body = await ReadAsync(root + "/search" + query, token);
            if (body == null || !JsonArray.TryParse(body, out var results))
                return null;

            JsonObject plain = null;
            foreach (var value in results)
            {
                if (value.ValueType != JsonValueType.Object)
                    continue;

                var row = value.GetObject();
                if (!row.TryGetValue("duration", out var seconds) || seconds.ValueType != JsonValueType.Number
                    || Math.Abs(seconds.GetNumber() - duration.TotalSeconds) > 3)
                    continue;

                if (!string.IsNullOrWhiteSpace(RadioDirectory.ReadText(row, "syncedLyrics")))
                    return row;
                if (plain == null && !string.IsNullOrWhiteSpace(RadioDirectory.ReadText(row, "plainLyrics")))
                    plain = row;
            }
            return plain;
        }

        private static async Task<string> ReadAsync(string uri, CancellationToken token)
        {
            using (var response = await Client.GetAsync(uri, token))
            {
                if (response.StatusCode == HttpStatusCode.NotFound)
                    return null;
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsStringAsync();
            }
        }
    }
}
