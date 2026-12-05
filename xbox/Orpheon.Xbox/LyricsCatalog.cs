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

        public static async Task<JsonObject> FindAsync(string title, string artist, TimeSpan duration, CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist) || duration <= TimeSpan.Zero)
                return null;

            var uri = "https://lrclib.net/api/get?track_name=" + Uri.EscapeDataString(title)
                + "&artist_name=" + Uri.EscapeDataString(artist)
                + "&duration=" + Math.Round(duration.TotalSeconds).ToString(CultureInfo.InvariantCulture);
            using (var response = await Client.GetAsync(uri, token))
            {
                if (response.StatusCode == HttpStatusCode.NotFound)
                    return null;
                response.EnsureSuccessStatusCode();
                var body = await response.Content.ReadAsStringAsync();
                return JsonObject.TryParse(body, out var lyrics) ? lyrics : null;
            }
        }
    }
}
