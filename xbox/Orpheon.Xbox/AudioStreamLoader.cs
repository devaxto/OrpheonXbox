// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media.Core;
using Windows.Media.Streaming.Adaptive;
using Windows.Storage.Streams;

namespace Orpheon.Xbox
{
    /// <summary>Creates a UWP MediaSource from an AudioStreamResult (direct URL, custom headers, or MPEG-DASH manifest).</summary>
    internal static class AudioStreamLoader
    {
        public static async Task<MediaSource> CreateMediaSourceAsync(AudioStreamResult stream, CancellationToken token)
        {
            if (stream == null)
                return null;

            if (!string.IsNullOrWhiteSpace(stream.Manifest))
            {
                var mpdBytes = Convert.FromBase64String(stream.Manifest);
                var mem = new InMemoryRandomAccessStream();
                await mem.WriteAsync(mpdBytes.AsBuffer());
                mem.Seek(0);

                var client = CreateWinRtHttpClient(stream.Headers);
                var result = await AdaptiveMediaSource.CreateFromStreamAsync(
                    mem,
                    new Uri("https://orpheon.local/manifest.mpd"),
                    "application/dash+xml",
                    client);
                if (result.Status == AdaptiveMediaSourceCreationStatus.Success && result.MediaSource != null)
                    return MediaSource.CreateFromAdaptiveMediaSource(result.MediaSource);
            }

            if (string.IsNullOrWhiteSpace(stream.Url))
                return null;

            var uri = new Uri(stream.Url);
            if (stream.Headers == null || stream.Headers.Count == 0)
                return MediaSource.CreateFromUri(uri);

            if (stream.Url.IndexOf(".m3u8", StringComparison.OrdinalIgnoreCase) >= 0 ||
                stream.Url.IndexOf(".mpd", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var client = CreateWinRtHttpClient(stream.Headers);
                var adaptive = await AdaptiveMediaSource.CreateFromUriAsync(uri, client);
                if (adaptive.Status == AdaptiveMediaSourceCreationStatus.Success && adaptive.MediaSource != null)
                    return MediaSource.CreateFromAdaptiveMediaSource(adaptive.MediaSource);
            }

            var rangeStream = await HttpRangeStream.OpenAsync(uri, stream.Headers, stream.MimeType, token).ConfigureAwait(false);
            return MediaSource.CreateFromStream(rangeStream, rangeStream.ContentType);
        }

        private static Windows.Web.Http.HttpClient CreateWinRtHttpClient(IDictionary<string, string> headers)
        {
            var client = new Windows.Web.Http.HttpClient();
            if (headers != null)
            {
                foreach (var kv in headers)
                    client.DefaultRequestHeaders.TryAppendWithoutValidation(kv.Key, kv.Value);
            }
            return client;
        }
    }

    /// <summary>Seekable HTTP range stream for UWP MediaSource with custom headers.</summary>
    internal sealed class HttpRangeStream : IRandomAccessStreamWithContentType
    {
        private readonly Uri uri;
        private readonly IDictionary<string, string> headers;
        private readonly HttpClient http;
        private ulong size;
        private ulong position;

        private HttpRangeStream(Uri uri, IDictionary<string, string> headers, HttpClient http, ulong size, string contentType)
        {
            this.uri = uri;
            this.headers = headers;
            this.http = http;
            this.size = size;
            ContentType = string.IsNullOrWhiteSpace(contentType) ? "audio/mpeg" : contentType;
        }

        public string ContentType { get; }
        public bool CanRead => true;
        public bool CanWrite => false;
        public ulong Position => position;

        public ulong Size
        {
            get => size;
            set => throw new NotSupportedException();
        }

        public static async Task<HttpRangeStream> OpenAsync(Uri uri, IDictionary<string, string> headers, string mimeHint, CancellationToken token)
        {
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            ulong length = 0;
            string contentType = mimeHint;

            using (var req = BuildRequest(HttpMethod.Get, uri, headers, 0, 0))
            using (var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                if (resp.Content.Headers.ContentRange?.Length != null)
                    length = (ulong)resp.Content.Headers.ContentRange.Length.Value;
                else if (resp.Content.Headers.ContentLength != null)
                    length = (ulong)resp.Content.Headers.ContentLength.Value;
                if (string.IsNullOrWhiteSpace(contentType))
                    contentType = resp.Content.Headers.ContentType?.MediaType;
            }

            return new HttpRangeStream(uri, headers, http, length, contentType);
        }

        private static HttpRequestMessage BuildRequest(HttpMethod method, Uri uri, IDictionary<string, string> headers, long from, long to)
        {
            var req = new HttpRequestMessage(method, uri);
            if (headers != null)
            {
                foreach (var kv in headers)
                    req.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
            }
            req.Headers.Range = new RangeHeaderValue(from, to);
            return req;
        }

        public IAsyncOperationWithProgress<IBuffer, uint> ReadAsync(IBuffer buffer, uint count, InputStreamOptions options)
        {
            return AsyncInfo.Run<IBuffer, uint>(async (token, progress) =>
            {
                if (count == 0 || (size > 0 && position >= size))
                    return buffer;

                var start = (long)position;
                var end = size > 0 ? Math.Min((long)size - 1, start + count - 1) : start + count - 1;
                using (var req = BuildRequest(HttpMethod.Get, uri, headers, start, end))
                using (var resp = await http.SendAsync(req, HttpCompletionOption.ResponseContentRead, token).ConfigureAwait(false))
                {
                    if (resp.StatusCode != HttpStatusCode.PartialContent && resp.StatusCode != HttpStatusCode.OK)
                        resp.EnsureSuccessStatusCode();
                    var bytes = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    var toCopy = Math.Min((int)count, bytes.Length);
                    if (toCopy > 0)
                    {
                        bytes.CopyTo(0, buffer, 0, toCopy);
                        buffer.Length = (uint)toCopy;
                        position += (ulong)toCopy;
                    }
                    else
                    {
                        buffer.Length = 0;
                    }
                    progress.Report((uint)toCopy);
                    return buffer;
                }
            });
        }

        public void Seek(ulong pos) => position = pos;
        public IInputStream GetInputStreamAt(ulong pos) { var c = CloneStream(); c.Seek(pos); return c; }
        public IOutputStream GetOutputStreamAt(ulong pos) => throw new NotSupportedException();
        public IRandomAccessStream CloneStream() => new HttpRangeStream(uri, headers, http, size, ContentType);
        public IAsyncOperationWithProgress<uint, uint> WriteAsync(IBuffer buffer) => throw new NotSupportedException();
        public IAsyncOperation<bool> FlushAsync() => throw new NotSupportedException();
        public void Dispose() { }
    }
}
