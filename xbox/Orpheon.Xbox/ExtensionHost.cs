// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Jint;
using Windows.Data.Json;

namespace Orpheon.Xbox
{
    internal sealed class AudioStreamResult
    {
        public string Url { get; set; } = "";
        public Dictionary<string, string> Headers { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public string MimeType { get; set; }
        public long? DurationMs { get; set; }
        public string ProviderId { get; set; }
        public string ProviderName { get; set; }
        public string Manifest { get; set; }
        public long? ExpiresInMs { get; set; }
        public int? BitDepth { get; set; }
        public int? SampleRate { get; set; }
        public string Codec { get; set; }
        public string Source { get; set; }

        public string QualityLabel
        {
            get
            {
                var parts = new List<string>();
                if (!string.IsNullOrWhiteSpace(Codec))
                    parts.Add(Codec.ToUpperInvariant());
                if (BitDepth.HasValue)
                    parts.Add(BitDepth.Value + "-bit");
                if (SampleRate.HasValue)
                {
                    var hz = SampleRate.Value;
                    parts.Add((hz % 1000 == 0 ? (hz / 1000).ToString(CultureInfo.InvariantCulture) : (hz / 1000.0).ToString("0.0", CultureInfo.InvariantCulture)) + " kHz");
                }
                if (parts.Count > 0)
                    return string.Join(" · ", parts);
                return string.IsNullOrWhiteSpace(Source) ? ProviderName : Source;
            }
        }
    }

    /// <summary>Runs installed Orpheon JS extensions (myspoti API v1) in a Jint sandbox.</summary>
    internal static class ExtensionHost
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        private static string cachedPrelude;
        private static readonly object PreludeLock = new object();

        public static Func<string> NowPlayingProvider { get; set; }
        public static Action<string, double> ControlHandler { get; set; }
        public static Action<string> NotifyHandler { get; set; }

        private static string GetPrelude()
        {
            lock (PreludeLock)
            {
                if (cachedPrelude != null)
                    return cachedPrelude;
                var path = Path.Combine(Windows.ApplicationModel.Package.Current.InstalledLocation.Path, "Assets", "prelude.js");
                cachedPrelude = File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : "";
                return cachedPrelude;
            }
        }

        public static Task<AudioStreamResult> ResolveAudioAsync(CatalogItem item, bool ahead, CancellationToken token)
        {
            return Task.Run(() =>
            {
                if (item == null)
                    return null;
                var extensions = ExtensionRegistry.List().Where(e => e.Enabled).ToList();
                if (extensions.Count == 0)
                    return null;

                var queryJson = BuildAudioQueryJson(item, ahead);
                foreach (var ext in extensions)
                {
                    if (token.IsCancellationRequested)
                        return null;
                    try
                    {
                        var raw = InvokeHook(ext.Id, "audio-source", queryJson, token);
                        if (string.IsNullOrWhiteSpace(raw) || raw == "null")
                            continue;
                        var parsed = ParseAudioStream(raw, ext.Id, ext.Name);
                        if (parsed != null)
                            return parsed;
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[ExtensionHost] {ext.Id} audio-source error: {ex.Message}");
                    }
                }
                return null;
            }, token);
        }

        public static Task<string> ResolveLyricsAsync(CatalogItem item, CancellationToken token)
        {
            return Task.Run(() =>
            {
                if (item == null)
                    return null;
                var extensions = ExtensionRegistry.List().Where(e => e.Enabled).ToList();
                if (extensions.Count == 0)
                    return null;

                var trackJson = BuildTrackInfoObject(item).Stringify();
                foreach (var ext in extensions)
                {
                    if (token.IsCancellationRequested)
                        return null;
                    try
                    {
                        var raw = InvokeHook(ext.Id, "lyrics", trackJson, token);
                        if (!string.IsNullOrWhiteSpace(raw) && raw != "null")
                            return raw;
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[ExtensionHost] {ext.Id} lyrics error: {ex.Message}");
                    }
                }
                return null;
            }, token);
        }

        public static string InvokeHook(string extensionId, string hookName, string inputJson, CancellationToken token)
        {
            var folder = ExtensionRegistry.FolderOf(extensionId);
            var manifest = ExtensionRegistry.ReadManifest(extensionId);
            if (manifest == null)
                return null;

            var mainFile = manifest.GetNamedString("main", "main.js");
            var scriptPath = Path.Combine(folder, mainFile);
            if (!File.Exists(scriptPath))
                return null;

            var script = File.ReadAllText(scriptPath, Encoding.UTF8);
            var prelude = GetPrelude();
            if (string.IsNullOrWhiteSpace(prelude))
                return null;

            var bridge = new HostBridge(extensionId, folder, manifest, script, prelude, token);
            var engine = CreateEngine(bridge);
            engine.Execute(prelude);
            engine.Execute(script);
            if (!bridge.ProvidedHooks.Contains(hookName))
                return null;

            var result = engine.Invoke("__dispatch", "hook", hookName, inputJson);
            if (result.IsNull() || result.IsUndefined())
                return null;
            return result.AsString();
        }

        private static Engine CreateEngine(HostBridge bridge)
        {
            var engine = new Engine(options =>
            {
                options.TimeoutInterval(TimeSpan.FromSeconds(15));
                options.MaxStatements(300_000);
                options.LimitRecursion(128);
            });
            engine.SetValue("__host", bridge);
            return engine;
        }

        private static JsonObject BuildTrackInfoObject(CatalogItem item)
        {
            var obj = new JsonObject();
            obj["id"] = JsonValue.CreateStringValue(item.Id ?? "");
            obj["uri"] = JsonValue.CreateStringValue("orpheon:track:" + (item.Id ?? ""));
            obj["title"] = JsonValue.CreateStringValue(item.Title ?? "");
            var artist = item.Subtitle ?? "";
            obj["artist"] = JsonValue.CreateStringValue(artist);
            var artists = new JsonArray();
            if (!string.IsNullOrWhiteSpace(artist))
            {
                foreach (var a in artist.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    artists.Add(JsonValue.CreateStringValue(a.Trim()));
            }
            obj["artists"] = artists;
            obj["album"] = JsonValue.CreateStringValue(item.Album ?? "");
            obj["durationMs"] = JsonValue.CreateNumberValue((long)Math.Max(0, item.DurationSeconds) * 1000L);
            if (!string.IsNullOrWhiteSpace(item.CoverUrl))
                obj["cover"] = JsonValue.CreateStringValue(item.CoverUrl);
            return obj;
        }

        private static string BuildAudioQueryJson(CatalogItem item, bool ahead)
        {
            var obj = BuildTrackInfoObject(item);
            obj["ahead"] = JsonValue.CreateBooleanValue(ahead);
            return obj.Stringify();
        }

        internal static AudioStreamResult ParseAudioStream(string json, string providerId, string providerName)
        {
            if (string.IsNullOrWhiteSpace(json) || json == "null")
                return null;
            var o = JsonObject.Parse(json);
            if (o.ContainsKey("outcome") && !o.ContainsKey("url") && !o.ContainsKey("manifest"))
                return null;
            var url = o.GetNamedString("url", "");
            var manifest = o.GetNamedString("manifest", "");
            if (string.IsNullOrWhiteSpace(url) && string.IsNullOrWhiteSpace(manifest))
                return null;

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (o.ContainsKey("headers") && o["headers"].ValueType == JsonValueType.Object)
            {
                foreach (var kv in o["headers"].GetObject())
                {
                    if (kv.Value.ValueType == JsonValueType.String)
                        headers[kv.Key] = kv.Value.GetString();
                }
            }

            return new AudioStreamResult
            {
                Url = url,
                Manifest = manifest,
                Headers = headers,
                MimeType = o.GetNamedString("mimeType", null),
                DurationMs = o.ContainsKey("durationMs") && o["durationMs"].ValueType == JsonValueType.Number ? (long?)o["durationMs"].GetNumber() : null,
                ExpiresInMs = o.ContainsKey("expiresInMs") && o["expiresInMs"].ValueType == JsonValueType.Number ? (long?)o["expiresInMs"].GetNumber() : null,
                BitDepth = o.ContainsKey("bitDepth") && o["bitDepth"].ValueType == JsonValueType.Number ? (int?)o["bitDepth"].GetNumber() : null,
                SampleRate = o.ContainsKey("sampleRate") && o["sampleRate"].ValueType == JsonValueType.Number ? (int?)o["sampleRate"].GetNumber() : null,
                Codec = o.GetNamedString("codec", null),
                Source = o.GetNamedString("source", null),
                ProviderId = providerId,
                ProviderName = providerName
            };
        }

        /// <summary>Bridge object exposed as __host inside Jint for prelude.js.</summary>
        public sealed class HostBridge
        {
            private readonly string extensionId;
            private readonly string folder;
            private readonly JsonObject manifest;
            private readonly string script;
            private readonly string prelude;
            private readonly CancellationToken token;
            private readonly object storageLock = new object();

            public HashSet<string> ProvidedHooks { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            public HostBridge(string extensionId, string folder, JsonObject manifest, string script, string prelude, CancellationToken token)
            {
                this.extensionId = extensionId;
                this.folder = folder;
                this.manifest = manifest;
                this.script = script;
                this.prelude = prelude;
                this.token = token;
            }

            public string locale() => CultureInfo.CurrentUICulture.Name;

            public string info()
            {
                var o = new JsonObject();
                o["id"] = JsonValue.CreateStringValue(manifest.GetNamedString("id", extensionId));
                o["name"] = JsonValue.CreateStringValue(manifest.GetNamedString("name", extensionId));
                o["version"] = JsonValue.CreateStringValue(manifest.GetNamedString("version", "1.0.0"));
                o["description"] = JsonValue.CreateStringValue(manifest.GetNamedString("description", ""));
                o["attest"] = JsonValue.CreateBooleanValue(false);
                return o.Stringify();
            }

            public void mayProvide(string hook)
            {
                if (!string.IsNullOrWhiteSpace(hook))
                    ProvidedHooks.Add(hook);
            }

            public void mayListen(string ev) { }

            public string http(string reqJson)
            {
                return SendOne(reqJson).GetAwaiter().GetResult();
            }

            public string httpAll(string reqsJson)
            {
                var arr = JsonArray.Parse(reqsJson);
                var tasks = new List<Task<string>>();
                foreach (var item in arr)
                {
                    if (tasks.Count >= 4)
                        break;
                    tasks.Add(SendOneSafe(item.Stringify()));
                }
                var results = Task.WhenAll(tasks).GetAwaiter().GetResult();
                var outArr = new JsonArray();
                foreach (var r in results)
                    outArr.Add(JsonObject.Parse(r));
                return outArr.Stringify();
            }

            private async Task<string> SendOneSafe(string reqJson)
            {
                try { return await SendOne(reqJson).ConfigureAwait(false); }
                catch (Exception ex)
                {
                    var err = new JsonObject();
                    err["error"] = JsonValue.CreateStringValue(ex.Message);
                    return err.Stringify();
                }
            }

            private async Task<string> SendOne(string reqJson)
            {
                var reqObj = JsonObject.Parse(reqJson);
                var url = reqObj.GetNamedString("url", "");
                var method = reqObj.GetNamedString("method", "GET").ToUpperInvariant();
                var request = new HttpRequestMessage(new HttpMethod(method), url);

                if (reqObj.ContainsKey("headers") && reqObj["headers"].ValueType == JsonValueType.Object)
                {
                    foreach (var kv in reqObj["headers"].GetObject())
                    {
                        var val = kv.Value.ValueType == JsonValueType.String ? kv.Value.GetString() : kv.Value.Stringify();
                        if (!kv.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                            request.Headers.TryAddWithoutValidation(kv.Key, val);
                    }
                }

                if (reqObj.ContainsKey("body") && reqObj["body"].ValueType == JsonValueType.String && method != "GET" && method != "HEAD")
                {
                    var bodyStr = reqObj["body"].GetString();
                    var contentType = "application/json";
                    if (reqObj.ContainsKey("headers") && reqObj["headers"].ValueType == JsonValueType.Object)
                    {
                        foreach (var kv in reqObj["headers"].GetObject())
                        {
                            if (kv.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase) && kv.Value.ValueType == JsonValueType.String)
                                contentType = kv.Value.GetString();
                        }
                    }
                    request.Content = new StringContent(bodyStr, Encoding.UTF8, contentType);
                }

                using (request)
                using (var response = await Http.SendAsync(request, token).ConfigureAwait(false))
                {
                    var respBody = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    var resObj = new JsonObject();
                    resObj["status"] = JsonValue.CreateNumberValue((int)response.StatusCode);
                    resObj["body"] = JsonValue.CreateStringValue(respBody ?? "");
                    var headersObj = new JsonObject();
                    foreach (var h in response.Headers)
                        headersObj[h.Key.ToLowerInvariant()] = JsonValue.CreateStringValue(string.Join(", ", h.Value));
                    resObj["headers"] = headersObj;
                    return resObj.Stringify();
                }
            }

            public string storageGet(string key)
            {
                lock (storageLock)
                {
                    var obj = LoadJsonFile("storage.json");
                    if (!obj.ContainsKey(key))
                        return null;
                    return obj[key].Stringify();
                }
            }

            public void storageSet(string key, string jsonValue)
            {
                lock (storageLock)
                {
                    var obj = LoadJsonFile("storage.json");
                    if (string.IsNullOrEmpty(jsonValue) || jsonValue == "null")
                        obj[key] = JsonValue.CreateNullValue();
                    else if (JsonValue.TryParse(jsonValue, out var parsed))
                        obj[key] = parsed;
                    else
                        obj[key] = JsonValue.CreateStringValue(jsonValue);
                    File.WriteAllText(Path.Combine(folder, "storage.json"), obj.Stringify(), Encoding.UTF8);
                }
            }

            public void storageRemove(string key)
            {
                lock (storageLock)
                {
                    var obj = LoadJsonFile("storage.json");
                    if (obj.Remove(key))
                        File.WriteAllText(Path.Combine(folder, "storage.json"), obj.Stringify(), Encoding.UTF8);
                }
            }

            public string setting(string key)
            {
                var settingsObj = LoadJsonFile("settings.json");
                if (settingsObj.ContainsKey(key))
                    return settingsObj[key].Stringify();

                if (manifest.ContainsKey("settings") && manifest["settings"].ValueType == JsonValueType.Array)
                {
                    foreach (var item in manifest["settings"].GetArray())
                    {
                        if (item.ValueType != JsonValueType.Object)
                            continue;
                        var s = item.GetObject();
                        if (s.GetNamedString("key", "") == key && s.ContainsKey("default"))
                            return s["default"].Stringify();
                    }
                }
                return null;
            }

            public string nowPlaying() => NowPlayingProvider?.Invoke() ?? "null";

            public bool control(string cmd, double arg)
            {
                ControlHandler?.Invoke(cmd, arg);
                return true;
            }

            public void notify(string text) => NotifyHandler?.Invoke(text);

            public string sourceRace(string hookName, string queryJson, string lanesJson)
            {
                var lanes = JsonArray.Parse(lanesJson);
                if (lanes.Count == 0)
                    return null;
                var qObj = JsonObject.Parse(queryJson);
                var tasks = new List<Task<string>>();
                foreach (var laneVal in lanes.Take(4))
                {
                    var lane = laneVal.GetString();
                    tasks.Add(Task.Run(() =>
                    {
                        try
                        {
                            var laneQuery = JsonObject.Parse(qObj.Stringify());
                            laneQuery["lane"] = JsonValue.CreateStringValue(lane);
                            var childBridge = new HostBridge(extensionId, folder, manifest, script, prelude, token);
                            var childEngine = CreateEngine(childBridge);
                            childEngine.Execute(prelude);
                            childEngine.Execute(script);
                            var res = childEngine.Invoke("__dispatch", "hook", hookName, laneQuery.Stringify());
                            if (res.IsNull() || res.IsUndefined())
                                return null;
                            var json = res.AsString();
                            return ParseAudioStream(json, extensionId, extensionId) != null ? json : null;
                        }
                        catch
                        {
                            return null;
                        }
                    }, token));
                }

                var remaining = new List<Task<string>>(tasks);
                while (remaining.Count > 0)
                {
                    var done = Task.WhenAny(remaining).GetAwaiter().GetResult();
                    remaining.Remove(done);
                    var val = done.GetAwaiter().GetResult();
                    if (!string.IsNullOrWhiteSpace(val))
                        return val;
                }
                return null;
            }

            public string authOpen(string url, string callback, bool hidden) => "";
            public string attestEnroll(string challenge) => throw new InvalidOperationException("Attest not supported on Xbox");
            public string attestPublicKey() => "null";
            public string attestSign(string text) => throw new InvalidOperationException("Attest not supported on Xbox");
            public void attestReset() { }
            public void whenOnline() { }
            public void refresh(string place) { }
            public void pagePost(string data) { }
            public void log(string msg) => Debug.WriteLine($"[Ext:{extensionId}] {msg}");

            public string util(string op, string arg)
            {
                switch (op)
                {
                    case "sleep":
                        if (int.TryParse(arg, out var ms) && ms > 0)
                            Thread.Sleep(Math.Min(ms, 2000));
                        return "";
                    case "base64Encode":
                        return Convert.ToBase64String(Encoding.UTF8.GetBytes(arg ?? ""));
                    case "base64Decode":
                        return Encoding.UTF8.GetString(Convert.FromBase64String(arg ?? ""));
                    case "md5":
                        using (var h = MD5.Create()) return Hex(h.ComputeHash(Encoding.UTF8.GetBytes(arg ?? "")));
                    case "sha1":
                        using (var h = SHA1.Create()) return Hex(h.ComputeHash(Encoding.UTF8.GetBytes(arg ?? "")));
                    case "sha256":
                        using (var h = SHA256.Create()) return Hex(h.ComputeHash(Encoding.UTF8.GetBytes(arg ?? "")));
                    case "hmacSha256":
                        var sep = (arg ?? "").IndexOf('\0');
                        var key = sep >= 0 ? arg.Substring(0, sep) : "";
                        var text = sep >= 0 ? arg.Substring(sep + 1) : (arg ?? "");
                        using (var h = new HMACSHA256(Encoding.UTF8.GetBytes(key)))
                            return Hex(h.ComputeHash(Encoding.UTF8.GetBytes(text)));
                    default:
                        return "";
                }
            }

            private JsonObject LoadJsonFile(string filename)
            {
                var path = Path.Combine(folder, filename);
                if (!File.Exists(path))
                    return new JsonObject();
                try { return JsonObject.Parse(File.ReadAllText(path, Encoding.UTF8)); }
                catch { return new JsonObject(); }
            }

            private static string Hex(byte[] bytes)
            {
                var sb = new StringBuilder(bytes.Length * 2);
                foreach (var b in bytes)
                    sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }
    }
}
