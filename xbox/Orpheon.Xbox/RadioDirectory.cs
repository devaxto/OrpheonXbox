// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;

namespace Orpheon.Xbox
{
    internal sealed class RadioDirectory
    {
        private static readonly string[] Mirrors =
        {
            "https://de1.api.radio-browser.info",
            "https://nl1.api.radio-browser.info"
        };

        private static readonly HttpClient Client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(8)
        };

        static RadioDirectory()
        {
            Client.DefaultRequestHeaders.UserAgent.ParseAdd("Orpheon-Xbox/1.0");
        }

        public async Task<IReadOnlyList<AudioEntry>> SearchAsync(string query, CancellationToken token)
        {
            var path = "/json/stations/search?hidebroken=true&limit=80&order=votes&reverse=true"
                + "&name=" + Uri.EscapeDataString(query.Trim());
            Exception failure = null;
            foreach (var mirror in Mirrors)
            {
                try
                {
                    using (var response = await Client.GetAsync(mirror + path, token))
                    {
                        response.EnsureSuccessStatusCode();
                        var json = await response.Content.ReadAsStringAsync();
                        if (JsonArray.TryParse(json, out var stations))
                            return ReadStations(stations);

                        failure = new FormatException("Invalid radio directory response.");
                    }
                }
                catch (Exception error) when (error is HttpRequestException || error is TaskCanceledException)
                {
                    token.ThrowIfCancellationRequested();
                    failure = error;
                }
            }

            throw new HttpRequestException("The radio directory is unavailable.", failure);
        }

        private static IReadOnlyList<AudioEntry> ReadStations(JsonArray json)
        {
            var results = new List<AudioEntry>();
            var seen = new HashSet<Uri>();
            foreach (var value in json)
            {
                if (value.ValueType != JsonValueType.Object)
                    continue;

                var row = value.GetObject();
                var name = ReadText(row, "name").Trim();
                var url = ReadText(row, "url_resolved").Trim();
                if (url.Length == 0)
                    url = ReadText(row, "url");

                if (name.Length == 0 || !TryReadStream(url, out var stream) || !seen.Add(stream))
                    continue;

                results.Add(new AudioEntry(name, ReadText(row, "country"), stream));
            }
            return results;
        }

        internal static string ReadText(JsonObject row, string property)
        {
            return row.TryGetValue(property, out var value) && value.ValueType == JsonValueType.String
                ? value.GetString()
                : "";
        }

        public static bool TryReadStream(string input, out Uri uri)
        {
            return Uri.TryCreate(input.Trim(), UriKind.Absolute, out uri)
                && (uri.Scheme == "https" || uri.Scheme == "http")
                && uri.Host.Length > 0
                && uri.UserInfo.Length == 0;
        }
    }

    public sealed class AudioEntry
    {
        public AudioEntry(string name, string details, Uri stream, bool isPreview = false, string artist = "", int durationSeconds = 0, string album = "")
        {
            Name = name;
            Details = details;
            Stream = stream;
            IsPreview = isPreview;
            Artist = artist;
            DurationSeconds = durationSeconds;
            Album = album;
        }

        public string Name { get; }
        public string Details { get; }
        public Uri Stream { get; }
        public bool IsPreview { get; }
        public string Artist { get; }
        public int DurationSeconds { get; }
        public string Album { get; }
    }
}
