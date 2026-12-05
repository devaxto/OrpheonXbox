// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;

namespace Orpheon.Xbox
{
    /// <summary>Receives phone setup over LAN (orpheon://pass), same protocol as Android PassServer.</summary>
    internal sealed class PassReceive : IDisposable
    {
        public const int MaxBody = 48 * 1024 * 1024;

        private readonly PassKeyPair keys = PassCrypto.KeyPair();
        private readonly byte[] token = PassCrypto.RandomBytes(16);
        private TcpListener listener;
        private CancellationTokenSource lifetime;
        private int done;

        public string InviteText { get; private set; }
        public event Action<string> Completed;
        public event Action Failed;

        public async Task StartAsync(string deviceName)
        {
            var host = LocalAddress() ?? throw new InvalidOperationException("No LAN address");
            listener = new TcpListener(IPAddress.Parse(host), 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            InviteText = BuildInvite(host, port, keys.PublicSpki, token, deviceName ?? "Xbox");
            lifetime = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            _ = Task.Run(() => ServeAsync(lifetime.Token));
            await Task.CompletedTask;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref done, 1) == 1)
                return;
            try { lifetime?.Cancel(); } catch { }
            try { listener?.Stop(); } catch { }
        }

        private async Task ServeAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested && Volatile.Read(ref done) == 0)
            {
                TcpClient client = null;
                try
                {
                    var accept = listener.AcceptTcpClientAsync();
                    var delay = Task.Delay(1000, token);
                    var finished = await Task.WhenAny(accept, delay).ConfigureAwait(false);
                    if (finished != accept)
                        continue;
                    client = await accept.ConfigureAwait(false);
                    await HandleAsync(client).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { break; }
                catch
                {
                    client?.Dispose();
                }
            }
            if (Interlocked.Exchange(ref done, 1) == 0)
                Failed?.Invoke();
        }

        private async Task HandleAsync(TcpClient client)
        {
            using (client)
            using (var stream = client.GetStream())
            {
                stream.ReadTimeout = 30000;
                stream.WriteTimeout = 30000;
                var request = await ReadLineAsync(stream).ConfigureAwait(false);
                if (request == null)
                    return;
                string contentLength = null;
                while (true)
                {
                    var line = await ReadLineAsync(stream).ConfigureAwait(false);
                    if (string.IsNullOrEmpty(line))
                        break;
                    if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                        contentLength = line.Substring(15).Trim();
                }
                if (!request.StartsWith("POST /pass ", StringComparison.Ordinal))
                {
                    await AnswerAsync(stream, 404, "not here").ConfigureAwait(false);
                    return;
                }
                if (!int.TryParse(contentLength, out var length) || length < 1 || length > MaxBody)
                {
                    await AnswerAsync(stream, 413, "too large").ConfigureAwait(false);
                    return;
                }
                var body = new byte[length];
                var read = 0;
                while (read < length)
                {
                    var n = await stream.ReadAsync(body, read, length - read).ConfigureAwait(false);
                    if (n <= 0)
                        return;
                    read += n;
                }

                try
                {
                    var parts = Encoding.UTF8.GetString(body).Split('.');
                    if (parts.Length != 3)
                        throw new InvalidOperationException("bad body");
                    var sealedBox = new PassCrypto.SealedBox(B64(parts[0]), B64(parts[1]), B64(parts[2]));
                    var plain = PassCrypto.Open(keys, token, sealedBox);
                    var json = Encoding.UTF8.GetString(plain);
                    var from = ApplyPayload(json);
                    await AnswerAsync(stream, 200, "ok").ConfigureAwait(false);
                    if (Interlocked.Exchange(ref done, 1) == 0)
                    {
                        try { listener.Stop(); } catch { }
                        Completed?.Invoke(from);
                    }
                }
                catch
                {
                    await AnswerAsync(stream, 403, "refused").ConfigureAwait(false);
                }
            }
        }

        private static string ApplyPayload(string json)
        {
            var root = JsonObject.Parse(json);
            var from = root.GetNamedString("from", "phone");
            ExtensionRegistry.ApplyPassPayload(root);
            if (root.ContainsKey("prefs") && root["prefs"].ValueType == JsonValueType.Object)
            {
                var prefs = root["prefs"].GetObject();
                if (prefs.ContainsKey("myspoti_prefs") && prefs["myspoti_prefs"].ValueType == JsonValueType.Object)
                {
                    var mine = prefs["myspoti_prefs"].GetObject();
                    // Account provider preference key varies; keep onboarded after Pass.
                    Session.Onboarded = true;
                    if (mine.ContainsKey("AccountProvider"))
                    {
                        var node = mine["AccountProvider"].GetObject();
                        var v = node.GetNamedString("v", Session.ProviderNone);
                        Session.AccountProvider = v;
                    }
                }
            }
            return from;
        }

        private static async Task AnswerAsync(Stream stream, int code, string text)
        {
            var body = Encoding.UTF8.GetBytes(text);
            var head = Encoding.UTF8.GetBytes(
                "HTTP/1.1 " + code + (code == 200 ? " OK" : " Error") +
                "\r\nContent-Type: text/plain\r\nContent-Length: " + body.Length +
                "\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(head, 0, head.Length).ConfigureAwait(false);
            await stream.WriteAsync(body, 0, body.Length).ConfigureAwait(false);
            await stream.FlushAsync().ConfigureAwait(false);
        }

        private static async Task<string> ReadLineAsync(Stream stream)
        {
            var buffer = new MemoryStream();
            while (true)
            {
                var b = stream.ReadByte();
                if (b < 0)
                    return buffer.Length == 0 ? null : Encoding.UTF8.GetString(buffer.ToArray());
                if (b == '\n')
                    return Encoding.UTF8.GetString(buffer.ToArray()).TrimEnd('\r');
                if (buffer.Length > 8192)
                    return null;
                buffer.WriteByte((byte)b);
                await Task.Yield();
            }
        }

        private static string BuildInvite(string host, int port, byte[] key, byte[] token, string name)
        {
            return "orpheon://pass?v=1&a=" + host + ":" + port +
                   "&k=" + B64u(key) + "&t=" + B64u(token) +
                   "&n=" + Uri.EscapeDataString(name.Length > 40 ? name.Substring(0, 40) : name);
        }

        private static string LocalAddress()
        {
            foreach (var ni in System.Net.FAKESECRET_g3h4i5j6k7l8m9n0o1p2())
            {
                if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up)
                    continue;
                if (ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
                    continue;
                foreach (var uni in ni.GetIPProperties().UnicastAddresses)
                {
                    if (uni.Address.AddressFamily != AddressFamily.InterNetwork)
                        continue;
                    var host = uni.Address.ToString();
                    if (IsPrivate(host))
                        return host;
                }
            }
            return null;
        }

        private static bool IsPrivate(string host)
        {
            var p = host.Split('.').Select(s => int.TryParse(s, out var n) ? n : -1).ToArray();
            if (p.Length != 4 || p.Any(n => n < 0 || n > 255))
                return false;
            return p[0] == 10 || (p[0] == 172 && p[1] >= 16 && p[1] <= 31) || (p[0] == 192 && p[1] == 168) || (p[0] == 169 && p[1] == 254);
        }

        private static byte[] B64(string s)
        {
            s = s.Replace('-', '+').Replace('_', '/');
            switch (s.Length % 4) { case 2: s += "=="; break; case 3: s += "="; break; }
            return Convert.FromBase64String(s);
        }

        private static string B64u(byte[] bytes) =>
            Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
