namespace Loupedeck.T3RingsPlugin
{
    using System;
    using System.Net;
    using System.Net.Sockets;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;

    // A tiny loopback page for pairing. Logi plugins have no settings dialog of their own, so the
    // Settings action opens this in the browser; it accepts one pair link and closes shortly after.
    // The page lives under a random path, only talks to its own origin, and caps what it reads.
    public sealed class SettingsServer : IDisposable
    {
        private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);
        private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);
        private const Int32 MaxBodyBytes = 64 * 1024;
        private const Int32 MaxHeaderChars = 32 * 1024;
        private const Int32 MaxConnections = 4;

        private readonly Object _lock = new Object();
        private readonly SemaphoreSlim _slots = new SemaphoreSlim(MaxConnections, MaxConnections);
        private TcpListener _listener;
        private CancellationTokenSource _cts;
        private Task _loop;
        private ISettingsHost _plugin;
        private String _origin;
        private String _nonce;

        public String Url { get; private set; }

        // Starts (or restarts) the page and returns its URL.
        public String Start(ISettingsHost plugin)
        {
            lock (this._lock)
            {
                this.StopLocked();
                this._plugin = plugin;

                for (var port = 47821; port < 47831; port++)
                {
                    try
                    {
                        var listener = new TcpListener(IPAddress.Loopback, port);
                        listener.Start();
                        this._listener = listener;
                        this._origin = $"http://127.0.0.1:{port}";
                        this._nonce = Guid.NewGuid().ToString("N");
                        this.Url = $"{this._origin}/{this._nonce}/";
                        break;
                    }
                    catch (SocketException)
                    {
                        // Port taken; try the next one.
                    }
                }

                if (this._listener == null)
                {
                    throw new T3Exception("Couldn't open a local settings page.");
                }

                this._cts = new CancellationTokenSource(Lifetime);
                var token = this._cts.Token;
                this._loop = Task.Run(() => this.AcceptAsync(token));
                return this.Url;
            }
        }

        private void StopLocked()
        {
            try
            {
                this._cts?.Cancel();
                this._listener?.Stop();
            }
            catch
            {
                // Already stopped.
            }

            this._listener = null;
            this._cts = null;
            this._loop = null;
        }

        private async Task AcceptAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await this._listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                }
                catch
                {
                    return;
                }

                try
                {
                    await this._slots.WaitAsync(ct).ConfigureAwait(false);
                }
                catch
                {
                    client.Dispose();
                    return;
                }

                _ = Task.Run(async () =>
                {
                    try
                    {
                        await this.HandleAsync(client, ct).ConfigureAwait(false);
                    }
                    finally
                    {
                        this._slots.Release();
                    }
                });
            }
        }

        private async Task HandleAsync(TcpClient client, CancellationToken ct)
        {
            using (client)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(RequestTimeout);
                try
                {
                    var stream = client.GetStream();
                    var request = await ReadRequestAsync(stream, timeout.Token).ConfigureAwait(false);
                    if (request == null)
                    {
                        return;
                    }

                    var (method, path, body, origin, site, host) = request.Value;
                    var response = await this.RouteAsync(method, path, body, origin, site, host).ConfigureAwait(false);
                    await WriteResponseAsync(stream, response).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    PluginLog.Warning(ex, "T3 Rings settings page request failed.");
                }
            }
        }

        private async Task<String> RouteAsync(String method, String path, String body, String origin, String site, String host)
        {
            var prefix = $"/{this._nonce}";
            if (this._nonce == null || !path.StartsWith(prefix, StringComparison.Ordinal))
            {
                return Page("Not found", "<p class=\"error\">Not found.</p>");
            }

            var relative = path[prefix.Length..];
            var expectedHost = this._origin["http://".Length..];
            var hostOk = host != null && (host.Equals(expectedHost, StringComparison.OrdinalIgnoreCase) || host.Equals("localhost:" + expectedHost.Split(':')[^1], StringComparison.OrdinalIgnoreCase));
            if (!hostOk)
            {
                return Page("Blocked", "<p class=\"error\">This page only answers on 127.0.0.1.</p>");
            }

            // The page only accepts its own forms. Browsers send Origin on a form POST; a request
            // without one, from another origin, or from a cross-site page cannot pair the plugin.
            if (method == "POST")
            {
                var sameOrigin = origin != null ? origin.TrimEnd('/') == this._origin : site == "same-origin";
                if (!sameOrigin || site == "cross-site" || relative != "/pair" && relative != "/disconnect")
                {
                    return Page("Blocked", "<p class=\"error\">This form didn't come from the T3 Rings settings page.</p>");
                }
            }

            if (relative == "/pair" && method == "POST")
            {
                var link = FormValue(body, "link");
                try
                {
                    var (settings, scopes) = await T3Pairing.RedeemAsync(link, CancellationToken.None).ConfigureAwait(false);
                    var pluginSettings = this._plugin.Settings;
                    pluginSettings.Url = settings.Url;
                    pluginSettings.Token = settings.Token;
                    pluginSettings.EnvironmentId = settings.EnvironmentId;
                    pluginSettings.Label = settings.Label;
                    pluginSettings.ExpiresAt = settings.ExpiresAt;
                    pluginSettings.Save();
                    this._plugin.EnsurePairedStatus();

                    var missing = new StringBuilder();
                    if (Array.IndexOf(scopes, T3Pairing.OperateScope) < 0)
                    {
                        missing.Append(" The link doesn't allow acting in T3 Code (orchestration:operate), so New Thread and the git actions will fail.");
                    }

                    if (Array.IndexOf(scopes, T3Pairing.SourceControlScope) < 0)
                    {
                        missing.Append(" The link doesn't allow source control (source-control:write), so Commit, Push and Create PR will fail.");
                    }

                    return Page("Paired", $"<p class=\"ok\">Paired with {Escape(settings.Label)}.</p>{missing}<p><a href=\"./\">Back</a></p>");
                }
                catch (T3Exception ex)
                {
                    return Page("Pairing failed", $"<p class=\"error\">{Escape(ex.Message)}</p><p><a href=\"./\">Back</a></p>");
                }
            }

            if (relative == "/disconnect" && method == "POST")
            {
                this._plugin.Settings.Clear();
                this._plugin.EnsurePairedStatus();
                return Page("Disconnected", "<p class=\"ok\">This plugin no longer has a T3 Code session.</p><p><a href=\"./\">Back</a></p>");
            }

            if ((relative == "/" || relative.Length == 0) && method == "GET")
            {
                var settings = this._plugin.Settings;
                var status = settings?.IsUsable == true
                    ? $"<p class=\"ok\">Paired with <b>{Escape(settings.Label)}</b> at <code>{Escape(settings.Url)}</code>.</p>"
                    : settings?.HasToken == true
                        ? "<p class=\"error\">The session expired. Paste a new pair link.</p>"
                        : "<p class=\"muted\">Not paired yet.</p>";

                var disconnect = settings?.HasToken == true
                    ? "<form method=\"post\" action=\"disconnect\"><button class=\"secondary\" type=\"submit\">Disconnect</button></form>"
                    : "";

                return Page("T3 Rings", $"""
                    {status}
                    <form method="post" action="pair">
                      <label for="link">T3 Code pair link</label>
                      <input id="link" name="link" type="text" autocomplete="off" spellcheck="false" placeholder="http://127.0.0.1:3773/pair#token=..." required>
                      <p class="muted">In T3 Code open <b>Settings &rarr; Sharing &amp; access</b> and create a pair link. It works once.</p>
                      <button type="submit">Pair</button>
                    </form>
                    {disconnect}
                    """);
            }

            return Page("Not found", "<p class=\"error\">Not found.</p>");
        }

        private static String Page(String title, String content) => $$"""
            <!doctype html>
            <html lang="en">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width,initial-scale=1">
              <title>{{title}} - T3 Rings</title>
              <style>
                :root { color-scheme: dark; }
                body { margin: 0; min-height: 100vh; display: grid; place-items: center; background: #0b0c0f; color: #e8e9ee; font: 15px/1.5 system-ui, -apple-system, Segoe UI, sans-serif; }
                main { width: min(560px, calc(100vw - 48px)); background: #121319; border: 1px solid #24262f; border-radius: 16px; padding: 28px; }
                h1 { margin: 0 0 4px; font-size: 22px; }
                .sub { margin: 0 0 22px; color: #9296a6; font-size: 13px; }
                label { display: block; font-weight: 600; margin-bottom: 8px; }
                input { width: 100%; box-sizing: border-box; padding: 11px 12px; border-radius: 9px; border: 1px solid #2c2f3a; background: #0b0c0f; color: inherit; font: inherit; }
                button { margin-top: 14px; padding: 10px 16px; border-radius: 9px; border: 0; background: #6d7cff; color: white; font: inherit; font-weight: 600; cursor: pointer; }
                button.secondary { background: #24262f; color: #e8e9ee; }
                form + form { margin-top: 18px; }
                .ok { color: #63d68a; }
                .error { color: #ff8a8d; }
                .muted { color: #9296a6; font-size: 13px; }
                code { background: #0b0c0f; padding: 2px 5px; border-radius: 5px; }
                a { color: #9aa7ff; }
              </style>
            </head>
            <body><main><h1>{{title}}</h1><p class="sub">T3 Code on the Logitech Actions Ring</p>{{content}}</main></body>
            </html>
            """;

        private static async Task<(String Method, String Path, String Body, String Origin, String Site, String Host)?> ReadRequestAsync(NetworkStream stream, CancellationToken ct)
        {
            var buffer = new Byte[8192];
            var received = new StringBuilder();
            while (!received.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
            {
                var count = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
                if (count == 0)
                {
                    return null;
                }

                received.Append(Encoding.UTF8.GetString(buffer, 0, count));
                if (received.Length > MaxHeaderChars)
                {
                    return null;
                }
            }

            var text = received.ToString();
            var split = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            var head = text[..split];
            var body = text[(split + 4)..];
            var lines = head.Split("\r\n");
            var first = lines[0].Split(' ');
            if (first.Length < 2)
            {
                return null;
            }

            var length = 0;
            String origin = null;
            String site = null;
            String host = null;
            foreach (var line in lines)
            {
                var colon = line.IndexOf(':');
                if (colon <= 0)
                {
                    continue;
                }

                var name = line[..colon];
                var value = line[(colon + 1)..].Trim();
                if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    Int32.TryParse(value, out length);
                }
                else if (name.Equals("Origin", StringComparison.OrdinalIgnoreCase))
                {
                    origin = value;
                }
                else if (name.Equals("Sec-Fetch-Site", StringComparison.OrdinalIgnoreCase))
                {
                    site = value;
                }
                else if (name.Equals("Host", StringComparison.OrdinalIgnoreCase))
                {
                    host = value;
                }
            }

            if (length < 0 || length > MaxBodyBytes)
            {
                return null;
            }

            var bodyBytes = Encoding.UTF8.GetByteCount(body);
            while (bodyBytes < length)
            {
                var count = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
                if (count == 0)
                {
                    break;
                }

                bodyBytes += count;
                if (bodyBytes > MaxBodyBytes)
                {
                    return null;
                }

                body += Encoding.UTF8.GetString(buffer, 0, count);
            }

            return (first[0].ToUpperInvariant(), first[1].Split('?')[0], body, origin, site, host);
        }

        private static async Task WriteResponseAsync(NetworkStream stream, String response)
        {
            var body = Encoding.UTF8.GetBytes(response);
            var head = Encoding.UTF8.GetBytes(
                "HTTP/1.1 200 OK\r\n"
                + "Content-Type: text/html; charset=utf-8\r\n"
                + $"Content-Length: {body.Length}\r\n"
                + "Cache-Control: no-store\r\n"
                + "Connection: close\r\n\r\n");
            await stream.WriteAsync(head).ConfigureAwait(false);
            await stream.WriteAsync(body).ConfigureAwait(false);
        }

        private static String FormValue(String body, String name)
        {
            foreach (var part in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var at = part.IndexOf('=');
                var key = at < 0 ? part : part[..at];
                if (WebUtility.UrlDecode(key) == name)
                {
                    return WebUtility.UrlDecode(at < 0 ? "" : part[(at + 1)..]);
                }
            }

            return "";
        }

        private static String Escape(String text) => WebUtility.HtmlEncode(text ?? "");

        public void Dispose()
        {
            lock (this._lock)
            {
                this.StopLocked();
            }
        }
    }
}
