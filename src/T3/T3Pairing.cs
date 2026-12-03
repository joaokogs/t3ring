namespace Loupedeck.T3RingsPlugin
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Net.Http.Headers;
        using System.Text.Json;
    using System.Text.Json.Nodes;
    using System.Threading;
    using System.Threading.Tasks;

    // The HTTP half of T3 Code's client API: well-known environment probe, pair-link code exchange,
    // and a fresh WebSocket ticket per connection.
    public static class T3Pairing
    {
        public const Int32 ProtocolVersion = 2;

        public const String ReadScope = "orchestration:read";
        public const String OperateScope = "orchestration:operate";
        public const String SourceControlScope = "source-control:write";

        private static readonly String[] RequestedScopes = { ReadScope, OperateScope, SourceControlScope };

        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

        public sealed record PairLink(String Url, String Code);

        public sealed record EnvironmentInfo(String Url, String EnvironmentId, String Label, Int32 ProtocolVersion);

        public static String ClientLabel => "T3 Rings";

        public static String ClientOs =>
            OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : "Linux";

        // Reads a pair link the way T3 Code writes it: `http://host:3773/pair#token=CODE`, the older
        // `?token=`, or a hosted link that names the host in `?host=`. Returns null when it isn't one.
        public static PairLink ParsePairLink(String raw)
        {
            if (String.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var link))
            {
                return null;
            }

            var code = "";
            var hash = link.Fragment.TrimStart('#');
            if (hash.Length > 0)
            {
                code = QueryValue(hash, "token") ?? "";
            }

            code = String.IsNullOrWhiteSpace(code) ? QueryValue(link.Query, "token") ?? "" : code;
            if (String.IsNullOrWhiteSpace(code))
            {
                return null;
            }

            var host = QueryValue(link.Query, "host");
            var target = String.IsNullOrWhiteSpace(host)
                ? link.ToString()
                : (host.Contains("://", StringComparison.Ordinal) ? host : $"https://{host}");

            var url = NormalizeUrl(target);
            return url == null ? null : new PairLink(url, code.Trim());
        }

        // A machine's origin; accepts ws(s) and drops any path, so a saved setting keeps pointing at the same server.
        public static String NormalizeUrl(String raw)
        {
            if (String.IsNullOrWhiteSpace(raw) || !Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri))
            {
                return null;
            }

            var scheme = uri.Scheme == "ws" ? "http" : uri.Scheme == "wss" ? "https" : uri.Scheme;
            if (scheme != "http" && scheme != "https")
            {
                return null;
            }

            var port = uri.IsDefaultPort ? "" : $":{uri.Port}";
            return $"{scheme}://{uri.Host}{port}";
        }

        // A pair link made on this computer names its LAN address; talking to it over loopback is faster
        // and survives a firewall rule that only allows local traffic.
        public static String PreferLoopback(String url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            {
                return url;
            }

            return IsThisComputer(uri.Host) ? $"{uri.Scheme}://127.0.0.1{(uri.IsDefaultPort ? "" : $":{uri.Port}")}" : url;
        }

        private static Boolean IsThisComputer(String hostname)
        {
            var host = hostname.Trim('[', ']').ToLowerInvariant();
            if (host == "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal) || host == "::1" || host == "0.0.0.0" || host.StartsWith("127.", StringComparison.Ordinal))
            {
                return true;
            }

            try
            {
                var addresses = Dns.GetHostAddresses(Dns.GetHostName()).Select(address => address.ToString()).ToHashSet();
                return addresses.Contains(host);
            }
            catch
            {
                return false;
            }
        }

        public static async Task<EnvironmentInfo> ReadEnvironmentAsync(String url, CancellationToken ct)
        {
            JsonNode body;
            try
            {
                using var response = await Http.GetAsync($"{url}/.well-known/t3/environment", ct).ConfigureAwait(false);
                var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    throw new T3Exception($"T3 Code at {HostOf(url)} answered {response.StatusCode}.");
                }

                body = ParseJson(text, HostOf(url));
            }
            catch (T3Exception)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                throw new T3Exception($"Couldn't reach T3 Code at {HostOf(url)}. Is the app running?");
            }

            var id = body?["environmentId"]?.GetValue<String>();
            if (String.IsNullOrWhiteSpace(id))
            {
                throw new T3Exception($"{HostOf(url)} doesn't look like a T3 Code environment.");
            }

            var version = body?["orchestrationProtocolVersion"]?.GetValue<Int32>() ?? 1;
            if (version < ProtocolVersion)
            {
                throw new T3Exception("This T3 Code is too old for the Actions Ring plugin. Update it.");
            }

            if (version > ProtocolVersion)
            {
                throw new T3Exception("T3 Code is newer than this plugin. Update T3 Rings.");
            }

            return new EnvironmentInfo(url, id, body?["label"]?.GetValue<String>() ?? HostOf(url), version);
        }

        // Spends a one-time pair link and keeps the Bearer session. The environment is checked first, so
        // a link to an incompatible server is not used up.
        public static async Task<(T3Settings Settings, String[] Scopes)> RedeemAsync(String rawLink, CancellationToken ct)
        {
            var link = ParsePairLink(rawLink);
            if (link == null)
            {
                throw new T3Exception("That doesn't look like a T3 Code pair link.");
            }

            var url = PreferLoopback(link.Url);
            var environment = await ReadEnvironmentAsync(url, ct).ConfigureAwait(false);

            var body = new Dictionary<String, String>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:token-exchange",
                ["subject_token"] = link.Code,
                ["subject_token_type"] = "urn:t3:params:oauth:token-type:environment-bootstrap",
                ["requested_token_type"] = "urn:ietf:params:oauth:token-type:access_token",
                ["scope"] = String.Join(' ', RequestedScopes),
                ["client_label"] = ClientLabel,
                ["client_device_type"] = "desktop",
                ["client_os"] = ClientOs,
            };

            HttpResponseMessage response;
            try
            {
                response = await Http.PostAsync($"{url}/oauth/token", new FormUrlEncodedContent(body), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                throw new T3Exception($"Couldn't reach T3 Code at {HostOf(url)}.");
            }

            using (response)
            {
                if (!response.IsSuccessStatusCode)
                {
                    if (response.StatusCode == HttpStatusCode.Unauthorized)
                    {
                        throw new T3Exception("That pair link was already used or has expired. Create a new one in T3 Code.");
                    }

                    throw new T3Exception($"T3 Code refused the pair link ({(Int32)response.StatusCode}).");
                }

                var json = ParseJson(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false), HostOf(url));

                var token = json?["access_token"]?.GetValue<String>();
                if (String.IsNullOrWhiteSpace(token))
                {
                    throw new T3Exception("T3 Code didn't return a session.");
                }

                var scopes = (json?["scope"]?.GetValue<String>() ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (!scopes.Contains(ReadScope))
                {
                    throw new T3Exception("That pair link doesn't grant read access to T3 Code.");
                }

                var lifetime = json?["expires_in"]?.GetValue<Int64>() ?? 30L * 86_400;
                return (new T3Settings
                {
                    Url = url,
                    Token = token,
                    EnvironmentId = environment.EnvironmentId,
                    Label = environment.Label,
                    ExpiresAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + (lifetime * 1000),
                }, scopes);
            }
        }

        // Re-checks the environment and mints a one-use WebSocket ticket. The returned URL carries the
        // ticket: never log it.
        public static async Task<String> SocketUrlAsync(T3Settings settings, CancellationToken ct)
        {
            var environment = await ReadEnvironmentAsync(settings.Url, ct).ConfigureAwait(false);
            if (environment.EnvironmentId != settings.EnvironmentId)
            {
                throw new T3Exception("Another T3 Code now answers at that address. Pair again.");
            }

            HttpRequestMessage Request(String path) => new HttpRequestMessage(HttpMethod.Post, $"{settings.Url}{path}")
            {
                Headers = { Authorization = new AuthenticationHeaderValue("Bearer", settings.Token) },
            };

            using var rpcTicket = await Http.SendAsync(Request("/api/auth/websocket-ticket/rpc"), ct).ConfigureAwait(false);
            var response = rpcTicket;
            if (rpcTicket.StatusCode == HttpStatusCode.NotFound)
            {
                response = await Http.SendAsync(Request("/api/auth/websocket-ticket"), ct).ConfigureAwait(false);
            }

            using (response)
            {
                if (response.StatusCode == HttpStatusCode.Unauthorized)
                {
                    throw new T3Exception("The T3 Code session ended. Open Settings and pair again.");
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw new T3Exception($"T3 Code wouldn't open a session ({(Int32)response.StatusCode}).");
                }

                var json = ParseJson(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false), HostOf(settings.Url));
                var ticket = json?["ticket"]?.GetValue<String>();
                if (String.IsNullOrWhiteSpace(ticket))
                {
                    throw new T3Exception("T3 Code didn't return a WebSocket ticket.");
                }

                var ws = settings.Url.StartsWith("https", StringComparison.OrdinalIgnoreCase) ? "wss" + settings.Url[5..] : "ws" + settings.Url[4..];
                return $"{ws}/ws?orchestrationProtocol={ProtocolVersion}&wsTicket={Uri.EscapeDataString(ticket)}";
            }
        }

        private static JsonNode ParseJson(String text, String host)
        {
            if (String.IsNullOrWhiteSpace(text))
            {
                throw new T3Exception($"{host} returned an empty response.");
            }

            try
            {
                return JsonNode.Parse(text);
            }
            catch (JsonException)
            {
                throw new T3Exception($"{host} returned a response T3 Rings couldn't read.");
            }
        }

        private static String HostOf(String url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Authority : url;

        private static String QueryValue(String query, String key)
        {
            foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var at = part.IndexOf('=');
                var name = at < 0 ? part : part[..at];
                if (Uri.UnescapeDataString(name) == key)
                {
                    return Uri.UnescapeDataString(at < 0 ? "" : part[(at + 1)..]);
                }
            }

            return null;
        }
    }

    // A failure the user can read; the message is shown on the action and in the plugin log.
    // `unknownOutcome` marks a git action the socket dropped or timed out in the middle of: it may
    // still have run on the server, so the action must not be fired again without checking T3 Code.
    public sealed class T3Exception : Exception
    {
        public T3Exception(String message, Boolean unknownOutcome = false)
            : base(message)
        {
            this.UnknownOutcome = unknownOutcome;
        }

        public Boolean UnknownOutcome { get; }
    }
}

