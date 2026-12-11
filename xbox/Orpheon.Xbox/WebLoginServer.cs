// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Networking.Connectivity;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;

namespace Orpheon.Xbox
{
    /// <summary>
    /// Local LAN HTTP server for Xbox TV pairing: scan QR on phone/PC browser and send Spotify sp_dc cookie or token.
    /// Avoids legacy EdgeHTML WebView login issues on Xbox.
    /// </summary>
    internal sealed class WebLoginServer : IDisposable
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        private StreamSocketListener listener;
        private string pkceClientId;
        private string pkceVerifier;
        public string Url { get; private set; } = "";

        public event Action<string> Completed;
        public event Action<string> StatusChanged;

        public async Task StartAsync()
        {
            listener = new StreamSocketListener();
            listener.ConnectionReceived += OnConnection;
            await listener.BindServiceNameAsync("0");
            var host = GetLocalIpv4() ?? "127.0.0.1";
            Url = $"http://{host}:{listener.Information.LocalPort}/";
        }

        public async Task<string> StartOAuthPkceAsync(string clientId)
        {
            pkceClientId = (clientId ?? "").Trim();
            var bytes = new byte[48];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create())
                rng.GetBytes(bytes);
            pkceVerifier = Base64Url(bytes);
            string challenge;
            using (var sha = System.Security.Cryptography.SHA256.Create())
                challenge = Base64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(pkceVerifier)));

            listener?.Dispose();
            listener = new StreamSocketListener();
            listener.ConnectionReceived += OnConnection;
            await listener.BindServiceNameAsync("8888");
            Url = "http://127.0.0.1:8888/";

            var scope = Uri.EscapeDataString("user-library-read playlist-read-private playlist-read-collaborative user-read-recently-played user-follow-read");
            var redirect = Uri.EscapeDataString("http://127.0.0.1:8888/callback");
            return $"https://accounts.spotify.com/authorize?client_id={Uri.EscapeDataString(pkceClientId)}&response_type=code&redirect_uri={redirect}&code_challenge_method=S256&code_challenge={challenge}&scope={scope}";
        }

        private static string Base64Url(byte[] data) =>
            Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        private async void OnConnection(StreamSocketListener sender, StreamSocketListenerConnectionReceivedEventArgs args)
        {
            using (var socket = args.Socket)
            {
                try
                {
                    using (var input = socket.InputStream.AsStreamForRead())
                    using (var output = socket.OutputStream.AsStreamForWrite())
                    {
                        var buffer = new byte[16384];
                        int read = await input.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                        if (read <= 0)
                            return;
                        var req = Encoding.UTF8.GetString(buffer, 0, read);
                        var firstLine = req.Split('\n').FirstOrDefault()?.Trim() ?? "";

                        if (firstLine.StartsWith("GET /callback", StringComparison.OrdinalIgnoreCase))
                        {
                            var pathAndQuery = firstLine.Split(' ').Skip(1).FirstOrDefault() ?? "";
                            var qIdx = pathAndQuery.IndexOf('?');
                            var query = qIdx >= 0 ? pathAndQuery.Substring(qIdx + 1) : "";
                            var code = ExtractField(query, "code");
                            if (!string.IsNullOrWhiteSpace(code) && !string.IsNullOrWhiteSpace(pkceClientId))
                            {
                                var ok = await ExchangePkceCodeAsync(pkceClientId, code, pkceVerifier).ConfigureAwait(false);
                                if (ok)
                                {
                                    await WriteHtmlAsync(output, "200 OK", "<h2>Signed in to Spotify!</h2><p>You can switch back to Orpheon on Xbox now.</p>").ConfigureAwait(false);
                                    Completed?.Invoke(Session.DisplayName);
                                    return;
                                }
                            }
                            await WriteHtmlAsync(output, "400 Bad Request", "<h2>Spotify login failed</h2><p>Could not exchange authorization code. Return to Orpheon and try again.</p>").ConfigureAwait(false);
                            return;
                        }

                        if (firstLine.StartsWith("POST ", StringComparison.OrdinalIgnoreCase))
                        {
                            var bodyIdx = req.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                            var body = bodyIdx >= 0 ? req.Substring(bodyIdx + 4) : "";
                            var tokenOrCookie = ExtractField(body, "cred");
                            var repo = ExtractField(body, "repo");

                            if (!string.IsNullOrWhiteSpace(repo))
                                _ = ExtensionInstaller.InstallFromGitHubAsync(repo, CancellationToken.None);

                            var ok = await TryApplySpotifyCredentialAsync(tokenOrCookie).ConfigureAwait(false);
                            if (ok)
                            {
                                await WriteHtmlAsync(output, "200 OK", "<h2>Connected!</h2><p>Orpheon on Xbox is now signed in. You can close this page.</p>").ConfigureAwait(false);
                                Completed?.Invoke(Session.DisplayName);
                            }
                            else
                            {
                                await WriteHtmlAsync(output, "400 Bad Request", RenderPage("Could not verify that Spotify sp_dc cookie or token. Check and try again.")).ConfigureAwait(false);
                            }
                        }
                        else
                        {
                            await WriteHtmlAsync(output, "200 OK", RenderPage(null)).ConfigureAwait(false);
                        }
                    }
                }
                catch
                {
                    // Ignore malformed client connection.
                }
            }
        }

        private static async Task<bool> ExchangePkceCodeAsync(string clientId, string code, string verifier)
        {
            try
            {
                var content = new FormUrlEncodedContent(new[]
                {
                    new System.Collections.Generic.KeyValuePair<string, string>("client_id", clientId),
                    new System.Collections.Generic.KeyValuePair<string, string>("grant_type", "authorization_code"),
                    new System.Collections.Generic.KeyValuePair<string, string>("code", code),
                    new System.Collections.Generic.KeyValuePair<string, string>("redirect_uri", "http://127.0.0.1:8888/callback"),
                    new System.Collections.Generic.KeyValuePair<string, string>("code_verifier", verifier)
                });
                using (var resp = await Http.PostAsync("https://accounts.spotify.com/api/token", content).ConfigureAwait(false))
                {
                    if (!resp.IsSuccessStatusCode)
                        return false;
                    var json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!JsonObject.TryParse(json, out var obj))
                        return false;
                    var accessToken = obj.GetNamedString("access_token", "");
                    var refreshToken = obj.GetNamedString("refresh_token", "");
                    if (string.IsNullOrWhiteSpace(accessToken))
                        return false;

                    Session.SpotifyClientId = clientId;
                    Session.SpotifyToken = accessToken;
                    if (!string.IsNullOrWhiteSpace(refreshToken))
                        Session.SpotifyRefreshToken = refreshToken;
                    var name = await SpotifyService.GetDisplayNameAsync(CancellationToken.None).ConfigureAwait(false);
                    Session.DisplayName = string.IsNullOrWhiteSpace(name) ? "Spotify" : name;
                    Session.SpotifySignedIn = true;
                    Session.CompleteOnboarding(Session.ProviderSpotify);
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        public static async Task<bool> TryApplySpotifyCredentialAsync(string rawInput)
        {
            var cred = (rawInput ?? "").Trim();
            if (string.IsNullOrWhiteSpace(cred))
                return false;

            // Strip "sp_dc=" prefix if pasted directly from cookie header
            if (cred.StartsWith("sp_dc=", StringComparison.OrdinalIgnoreCase))
                cred = cred.Substring("sp_dc=".Length).Trim();
            if (cred.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                cred = cred.Substring("Bearer ".Length).Trim();

            string accessToken = null;
            // 1) Try scraping <script id="session"> from open.spotify.com with Cookie: sp_dc=...
            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Get, "https://open.spotify.com/"))
                {
                    req.Headers.TryAddWithoutValidation("Cookie", "sp_dc=" + cred);
                    req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
                    req.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
                    using (var resp = await Http.SendAsync(req).ConfigureAwait(false))
                    {
                        if (resp.IsSuccessStatusCode)
                        {
                            var html = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                            var m = System.Text.RegularExpressions.Regex.Match(html ?? "", "\"accessToken\"\\s*:\\s*\"([^\"]+)\"");
                            if (m.Success && !string.IsNullOrWhiteSpace(m.Groups[1].Value))
                                accessToken = m.Groups[1].Value;
                        }
                    }
                }
            }
            catch { }

            // 2) Fallback: try /get_access_token
            if (string.IsNullOrWhiteSpace(accessToken))
            {
                try
                {
                    using (var req = new HttpRequestMessage(HttpMethod.Get, "https://open.spotify.com/get_access_token?reason=init&productType=web-player"))
                    {
                        req.Headers.TryAddWithoutValidation("Cookie", "sp_dc=" + cred);
                        req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
                        using (var resp = await Http.SendAsync(req).ConfigureAwait(false))
                        {
                            if (resp.IsSuccessStatusCode)
                            {
                                var json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                                if (JsonObject.TryParse(json, out var obj))
                                {
                                    var tok = obj.GetNamedString("accessToken", "");
                                    var anon = obj.GetNamedBoolean("isAnonymous", true);
                                    if (!string.IsNullOrWhiteSpace(tok) && !anon)
                                        accessToken = tok;
                                }
                            }
                        }
                    }
                }
                catch { }
            }

            if (string.IsNullOrWhiteSpace(accessToken))
                accessToken = cred;

            Session.SpotifyToken = accessToken;
            var name = await SpotifyService.GetDisplayNameAsync(CancellationToken.None).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(name))
            {
                Session.DisplayName = name;
                Session.SpotifySignedIn = true;
                Session.CompleteOnboarding(Session.ProviderSpotify);
                return true;
            }

            // If /v1/me failed, clear invalid token
            Session.SpotifyToken = "";
            Session.SpotifySignedIn = false;
            return false;
        }

        private static string ExtractField(string formBody, string key)
        {
            foreach (var part in (formBody ?? "").Split('&'))
            {
                var eq = part.IndexOf('=');
                if (eq <= 0)
                    continue;
                var k = WebUtility.UrlDecode(part.Substring(0, eq));
                if (string.Equals(k, key, StringComparison.Ordinal))
                    return WebUtility.UrlDecode(part.Substring(eq + 1));
            }
            return "";
        }

        private static string RenderPage(string error)
        {
            var errHtml = string.IsNullOrWhiteSpace(error)
                ? ""
                : $"<div style='background:#5c1a1a;padding:12px;border-radius:8px;margin-bottom:16px;'>{WebUtility.HtmlEncode(error)}</div>";
            return "<!doctype html><html><head><meta name='viewport' content='width=device-width,initial-scale=1'>" +
                   "<title>Orpheon Xbox Sign-In</title>" +
                   "<style>body{font-family:system-ui,sans-serif;background:#121212;color:#fff;max-width:480px;margin:24px auto;padding:16px}" +
                   "input,textarea{width:100%;box-sizing:border-box;padding:12px;border-radius:8px;border:1px solid #333;background:#222;color:#fff;margin:8px 0 16px}" +
                   "button{width:100%;padding:14px;border-radius:24px;border:0;background:#1DB954;color:#000;font-weight:700;font-size:16px;cursor:pointer}" +
                   "p{color:#b3b3b3;font-size:14px;line-height:1.5}</style></head><body>" +
                   "<h1>Orpheon Xbox</h1>" + errHtml +
                   "<p>Sign in on <b>open.spotify.com</b> on your phone or PC, then paste your <b>sp_dc</b> cookie (or Bearer access token) below to link your Spotify library to Xbox.</p>" +
                   "<form method='POST'>" +
                   "<label>Spotify sp_dc cookie or Access Token</label>" +
                   "<textarea name='cred' rows='3' placeholder='Paste sp_dc value or Bearer token...' required></textarea>" +
                   "<label>Optional: Audio-source extension (GitHub owner/repo)</label>" +
                   "<input name='repo' placeholder='e.g. owner/repo' />" +
                   "<button type='submit'>Connect to Xbox</button>" +
                   "</form></body></html>";
        }

        private static async Task WriteHtmlAsync(Stream output, string status, string html)
        {
            var bodyBytes = Encoding.UTF8.GetBytes(html);
            var header = $"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bodyBytes.Length}\r\nConnection: close\r\n\r\n";
            var headerBytes = Encoding.ASCII.GetBytes(header);
            await output.WriteAsync(headerBytes, 0, headerBytes.Length).ConfigureAwait(false);
            await output.WriteAsync(bodyBytes, 0, bodyBytes.Length).ConfigureAwait(false);
            await output.FlushAsync().ConfigureAwait(false);
        }

        private static string GetLocalIpv4()
        {
            foreach (var host in NetworkInformation.GetHostNames())
            {
                if (host.Type == Windows.Networking.HostNameType.Ipv4 && host.IPInformation != null && !host.CanonicalName.StartsWith("127.", StringComparison.Ordinal))
                    return host.CanonicalName;
            }
            return null;
        }

        public void Dispose()
        {
            listener?.Dispose();
            listener = null;
        }
    }
}
