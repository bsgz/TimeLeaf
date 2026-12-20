using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Logging;

namespace TimeLeaf;

/// <summary>One start per instance. Callbacks run on worker threads, never on the WPF dispatcher.</summary>
public sealed class IntegrationHost : IDisposable
{
#if MENUTEST
    internal const int LocalPort = 49831;
#else
    internal const int LocalPort = 47831;
#endif
    private const int LanPort = 47832;
    private const int BodyLimit = 2048, RpcLineLimit = 65536, ResultLimit = 4 * 1024 * 1024;
    private const long MaxSequence = 9007199254740991L;
    private readonly Func<DateTime, DateTime, object> query;
    private readonly Action<string, string, string, long> browser;
    private readonly SemaphoreSlim lifecycle = new(1, 1), readers = new(2, 2), writers = new(1, 1);
    private readonly Dictionary<string, long> lastSequence = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource shutdown = new();
    private IWebHost? server;
    private X509Certificate2? certificate;
    private int disposed;
    private bool started;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 48 };

    public IntegrationHost(Func<DateTime, DateTime, object> query, Action<string, string, string, long> browser)
    {
        this.query = query ?? throw new ArgumentNullException(nameof(query));
        this.browser = browser ?? throw new ArgumentNullException(nameof(browser));
    }

    public async Task StartAsync(bool enableApi, bool enableBrowser, string readToken, string browserToken,
        string remoteIp, string pfxPath, string pfxPassword)
    {
        await lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed != 0, this);
            if (started) throw new InvalidOperationException("集成服务已启动，请先释放旧实例。");
            if (!enableApi && !enableBrowser) return;
            var readKey = enableApi ? Key(readToken) : null;
            var browserKey = enableBrowser ? Key(browserToken) : null;
            if (!string.IsNullOrWhiteSpace(readToken) && string.Equals(readToken, browserToken, StringComparison.Ordinal))
                throw new ArgumentException("查询令牌和浏览器令牌必须不同。");

            IPAddress? lan = null;
            if (enableApi && !string.IsNullOrWhiteSpace(remoteIp))
            {
                if (!IPAddress.TryParse(remoteIp, out lan) || lan.ToString() != remoteIp || !Private(lan) ||
                    !NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up &&
                        n.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                        n.GetIPProperties().UnicastAddresses.Any(a => a.Address.Equals(lan))))
                    throw new ArgumentException("远程监听地址必须是本机已启用网卡上的私有 IPv4 地址。");
                if (string.IsNullOrEmpty(pfxPath) || !Path.IsPathFullyQualified(pfxPath) || pfxPath.StartsWith(@"\\", StringComparison.Ordinal))
                    throw new ArgumentException("请提供本地 PFX 证书的绝对路径。");
                try
                {
                    certificate = X509CertificateLoader.LoadPkcs12FromFile(pfxPath, pfxPassword,
                        // Windows Schannel needs a user key container, not an ephemeral CNG key.
                        OperatingSystem.IsWindows() ? X509KeyStorageFlags.UserKeySet : X509KeyStorageFlags.EphemeralKeySet);
                    if (!certificate.HasPrivateKey || DateTime.Now < certificate.NotBefore || DateTime.Now >= certificate.NotAfter)
                        throw new CryptographicException();
                }
                catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException)
                {
                    throw new InvalidOperationException("无法加载有效的 HTTPS 证书，请检查 PFX 文件、密码、私钥和有效期。");
                }
            }

            // No appsettings, command-line configuration, development error pages, request logs or URL-based binds.
            var host = new WebHostBuilder()
                .UseSetting(WebHostDefaults.PreventHostingStartupKey, "true")
                .UseSetting(WebHostDefaults.PreferHostingUrlsKey, "false")
                .UseSetting(WebHostDefaults.SuppressStatusMessagesKey, "true")
                .UseSetting(WebHostDefaults.DetailedErrorsKey, "false")
                .UseKestrel(k =>
                {
                    k.AddServerHeader = false;
                    k.Limits.MaxConcurrentConnections = 32;
                    k.Limits.MaxRequestBodySize = BodyLimit;
                    k.Limits.MaxRequestHeadersTotalSize = 8192;
                    k.Limits.MaxRequestHeaderCount = 40;
                    k.Limits.MaxRequestLineSize = 1024;
                    k.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(5);
                    k.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(10);
                    k.Listen(IPAddress.Loopback, LocalPort, l => l.Protocols = HttpProtocols.Http1);
                    if (lan != null) k.Listen(lan, LanPort, l =>
                    {
                        l.Protocols = HttpProtocols.Http1;
                        l.UseHttps(tls =>
                        {
                            tls.ServerCertificate = certificate;
                            tls.SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13;
                            tls.HandshakeTimeout = TimeSpan.FromSeconds(5);
                        });
                    });
                })
                .ConfigureLogging(log => log.ClearProviders())
                .Configure(app => app.Run(ctx => HandleAsync(ctx, readKey, browserKey, lan)))
                .Build();
            server = host;
            await host.StartAsync(shutdown.Token).ConfigureAwait(false);
            started = true;
        }
        catch
        {
            if (!started) Release();
            throw;
        }
        finally { lifecycle.Release(); }
    }

    private void Release()
    {
        try { server?.Dispose(); }
        finally { server = null; certificate?.Dispose(); certificate = null; }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        shutdown.Cancel();
        lifecycle.Wait();
        try
        {
            if (server != null)
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try { server.StopAsync(limit.Token).ConfigureAwait(false).GetAwaiter().GetResult(); }
                catch (OperationCanceledException) { }
            }
        }
        finally { Release(); lifecycle.Release(); shutdown.Dispose(); }
    }

    private static bool Private(IPAddress? address)
    {
        if (address?.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = address.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
    }

    private static byte[] Key(string token)
    {
        if (string.IsNullOrEmpty(token) || token.Length is < 24 or > 256 ||
            token.Any(c => !char.IsAsciiLetterOrDigit(c) && !"-._~+/=".Contains(c)))
            throw new ArgumentException("请配置独立的随机 Bearer 令牌（24–256 个 ASCII 令牌字符）。");
        return SHA256.HashData(Encoding.ASCII.GetBytes(token));
    }

    private static bool Authorized(HttpRequest request, byte[] expected)
    {
        var values = request.Headers.Authorization;
        if (values.Count != 1 || values[0] is not string s || s.Length is < 31 or > 263 ||
            !s.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return false;
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(s[7..]));
        return CryptographicOperations.FixedTimeEquals(expected, digest);
    }

    private static bool ExtensionOrigin(string text)
    {
        const string prefix = "chrome-extension://";
        return text.Length == prefix.Length + 32 && text.StartsWith(prefix, StringComparison.Ordinal) &&
            text[prefix.Length..].All(c => c >= 'a' && c <= 'p');
    }

    private async Task HandleAsync(HttpContext context, byte[]? readKey, byte[]? browserKey, IPAddress? lan)
    {
        var req = context.Request;
        var res = context.Response;
        var con = context.Connection;
        res.Headers.CacheControl = "no-store";
        res.Headers["X-Content-Type-Options"] = "nosniff";
        res.Headers["Referrer-Policy"] = "no-referrer";
        try
        {
            bool local = con.LocalPort == LocalPort && !req.IsHttps && IPAddress.Loopback.Equals(con.LocalIpAddress) &&
                         IPAddress.Loopback.Equals(con.RemoteIpAddress);
            bool remote = lan != null && con.LocalPort == LanPort && req.IsHttps && lan.Equals(con.LocalIpAddress) && Private(con.RemoteIpAddress);
            if ((!local && !remote) || req.Host.Value != $"{con.LocalIpAddress}:{con.LocalPort}") { res.StatusCode = 403; return; }
            bool read = req.Path.Value == "/v1/usage" && readKey != null;
            bool write = local && req.Path.Value == "/v1/browser" && browserKey != null;
            if (!read && !write) { res.StatusCode = 404; return; }
            if (req.Headers.TryGetValue("Origin", out var origins))
            {
                if (!write || origins.Count != 1 || origins[0] is not string origin || !ExtensionOrigin(origin))
                { res.StatusCode = 403; return; }
                res.Headers.AccessControlAllowOrigin = origin;
                res.Headers.Vary = "Origin";
                if (HttpMethods.IsOptions(req.Method) && req.Headers.AccessControlRequestMethod.ToString() == "POST")
                {
                    res.Headers.AccessControlAllowMethods = "POST";
                    res.Headers.AccessControlAllowHeaders = "Authorization, Content-Type";
                    res.StatusCode = 204; return;
                }
            }
            if (read ? !HttpMethods.IsGet(req.Method) : !HttpMethods.IsPost(req.Method))
            { res.Headers.Allow = read ? "GET" : "POST"; res.StatusCode = 405; return; }
            if (!Authorized(req, read ? readKey! : browserKey!))
            { res.Headers.WWWAuthenticate = "Bearer"; res.StatusCode = 401; return; }
            if (shutdown.IsCancellationRequested) { res.StatusCode = 503; return; }
            if (read)
            {
                var q = req.Query;
                if (req.ContentLength > 0 || req.Headers.ContainsKey("Transfer-Encoding") || q.Count != 2 ||
                    q["from"].Count != 1 || q["to"].Count != 1 || !Range(q["from"][0], q["to"][0], out var a, out var b))
                { res.StatusCode = 400; return; }
                if (!readers.Wait(0)) { res.StatusCode = 429; return; }
                try
                {
                    context.RequestAborted.ThrowIfCancellationRequested();
                    var result = QueryBytes(query, a, b);
                    res.ContentType = "application/json; charset=utf-8";
                    res.ContentLength = result.Length;
                    await res.Body.WriteAsync(result, context.RequestAborted).ConfigureAwait(false);
                }
                finally { readers.Release(); }
                return;
            }
            if (req.QueryString.HasValue || req.Headers.ContainsKey("Content-Encoding") ||
                !string.Equals(req.ContentType?.Split(';')[0].Trim(), "application/json", StringComparison.OrdinalIgnoreCase))
            { res.StatusCode = 415; return; }
            if (req.ContentLength > BodyLimit) { res.StatusCode = 413; return; }
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, shutdown.Token);
            limit.CancelAfter(TimeSpan.FromSeconds(5));
            JsonDocument doc;
            try { doc = await JsonDocument.ParseAsync(req.Body, new JsonDocumentOptions { MaxDepth = 3 }, limit.Token).ConfigureAwait(false); }
            catch (JsonException) { res.StatusCode = 400; return; }
            using (doc)
            {
                if (!BrowserInput(doc.RootElement, out var app, out var host, out var client, out long seq))
                { res.StatusCode = 400; return; }
                if (!writers.Wait(0)) { res.StatusCode = 429; return; }
                try
                {
                    var key = app + ":" + client;
                    if (lastSequence.TryGetValue(key, out var last))
                    { if (seq <= last) { res.StatusCode = 409; return; } }
                    else if (lastSequence.Count >= 256) { res.StatusCode = 429; return; }
                    limit.Token.ThrowIfCancellationRequested();
                    browser(app, host, client, seq);
                    lastSequence[key] = seq;
                    res.StatusCode = 200;
                }
                finally { writers.Release(); }
            }
        }
        catch (Exception e)
        {
            if (res.HasStarted) { context.Abort(); return; }
            res.StatusCode = e switch
            {
                Microsoft.AspNetCore.Http.BadHttpRequestException bad => bad.StatusCode,
                OperationCanceledException => 408,
                TooLargeException => 422,
                _ => 500
            };
        }
    }

    private static string? Text(JsonElement obj, string key) => obj.ValueKind == JsonValueKind.Object &&
        obj.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool BrowserInput(JsonElement obj, out string app, out string host, out string client, out long seq)
    {
        app = Text(obj, "browser") ?? "";
        client = Text(obj, "client") ?? "";
        var raw = Text(obj, "host");
        host = ""; seq = 0;
        if (app is not ("msedge" or "chrome" or "brave" or "vivaldi" or "opera") || raw == null ||
            client.Length is < 1 or > 64 || client.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-') ||
            obj.EnumerateObject().Count() != 4 || !obj.TryGetProperty("seq", out var n) || n.ValueKind != JsonValueKind.Number ||
            !n.TryGetInt64(out seq) || seq < 0 || seq > MaxSequence) return false;
        if (raw.Length == 0) return true;
        if (raw.Length > 253 || raw.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))) return false;
        try { host = new IdnMapping { UseStd3AsciiRules = true }.GetAscii(raw).ToLowerInvariant(); }
        catch (ArgumentException) { return false; }
        if (host.Length > 253 || !host.Contains('.') || IPAddress.TryParse(host, out _)) return false;
        var labels = host.Split('.');
        return labels[^1].Any(char.IsAsciiLetter) && labels.All(s => s.Length is >= 1 and <= 63 && s[0] != '-' && s[^1] != '-' &&
            s.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'));
    }

    private static readonly string[] WallFormats = ["yyyy-MM-dd", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss"];
    private static readonly string[] ZonedFormats = ["yyyy-MM-dd'T'HH:mmzzz", "yyyy-MM-dd'T'HH:mm:sszzz", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz"];
    private static bool Instant(string? value, out DateTime local)
    {
        local = default;
        if (value == null || value.Length is < 10 or > 35) return false;
        if (DateTime.TryParseExact(value, WallFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var wall))
        {
            if (TimeZoneInfo.Local.IsInvalidTime(wall)) return false;
            local = DateTime.SpecifyKind(wall, DateTimeKind.Local); return true;
        }
        if (value.EndsWith('Z')) value = value[..^1] + "+00:00";
        if (!DateTimeOffset.TryParseExact(value, ZonedFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto)) return false;
        local = dto.LocalDateTime; return true;
    }
    private static bool Range(string? from, string? to, out DateTime start, out DateTime end)
    {
        end = default;
        return Instant(from, out start) && Instant(to, out end) && start.Year >= 1970 && end.Year <= 9998 &&
            end > start && end.ToUniversalTime() > start.ToUniversalTime() && end - start <= TimeSpan.FromDays(366);
    }

    private sealed class TooLargeException : Exception { }
    private sealed class LimitedStream : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count)
        { if (Position + count > ResultLimit) throw new TooLargeException(); base.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer)
        { if (Position + buffer.Length > ResultLimit) throw new TooLargeException(); base.Write(buffer); }
    }
    private static byte[] QueryBytes(Func<DateTime, DateTime, object> query, DateTime start, DateTime end)
    {
        using var output = new LimitedStream();
        JsonSerializer.Serialize(output, query(start, end), Json);
        return output.ToArray();
    }

    /// <summary>Invoke before WPF/single-instance startup, from a process with redirected stdin/stdout.</summary>
    public static async Task RunMcpAsync(Func<DateTime, DateTime, object> query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var input = Console.OpenStandardInput();
        var output = Console.OpenStandardOutput();
        // This is a dedicated stdio process. Even accidental Console.WriteLine in the callback must not corrupt RPC.
        var saved = Console.Out;
        Console.SetOut(TextWriter.Null);
        try
        {
            var rpc = new Rpc(query);
            byte[] chunk = new byte[4096], line = new byte[RpcLineLimit];
            int length = 0;
            bool overflow = false;
            while (true)
            {
                int count = await input.ReadAsync(chunk.AsMemory()).ConfigureAwait(false);
                for (int i = 0; i < count || (count == 0 && i == 0); i++)
                {
                    if (count != 0 && chunk[i] != 10)
                    {
                        if (length < line.Length) line[length++] = chunk[i]; else overflow = true;
                        continue;
                    }
                    if (length > 0 && line[length - 1] == 13) length--;
                    if (length > 0 || overflow)
                    {
                        var reply = overflow ? Rpc.Error(null, -32600, "Message too large") : rpc.Dispatch(line.AsMemory(0, length));
                        if (reply != null)
                        {
                            var bytes = JsonSerializer.SerializeToUtf8Bytes(reply, Json);
                            await output.WriteAsync(bytes).ConfigureAwait(false);
                            await output.WriteAsync(Newline).ConfigureAwait(false);
                            await output.FlushAsync().ConfigureAwait(false);
                        }
                    }
                    length = 0; overflow = false;
                }
                if (count == 0) break;
            }
        }
        finally { Console.SetOut(saved); }
    }
    private static readonly byte[] Newline = [10];

    private sealed class Rpc(Func<DateTime, DateTime, object> query)
    {
        private int state;
        private static readonly string[] Versions = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];
        private static readonly object Tool = new
        {
            name = "usage",
            description = "Read local TimeLeaf usage statistics for [from,to), up to 366 days. ISO 8601; timezone defaults to the host's local time.",
            inputSchema = new
            {
                type = "object",
                properties = new { from = new { type = "string", description = "Inclusive start" }, to = new { type = "string", description = "Exclusive end" } },
                required = new[] { "from", "to" }, additionalProperties = false
            },
            annotations = new { readOnlyHint = true, destructiveHint = false, idempotentHint = true, openWorldHint = false }
        };
        internal static object Error(object? id, int code, string message) => new { jsonrpc = "2.0", id, error = new { code, message } };
        private static object Success(object id, object result) => new { jsonrpc = "2.0", id, result };
        private static object Content(object id, string text, bool isError) => Success(id, new { content = new[] { new { type = "text", text } }, isError });

        internal object? Dispatch(ReadOnlyMemory<byte> line)
        {
            object? id = null;
            try
            {
                using var doc = JsonDocument.Parse(line, new JsonDocumentOptions { MaxDepth = 24 });
                var root = doc.RootElement;
                if (Text(root, "jsonrpc") != "2.0" || Text(root, "method") is not string method)
                    return Error(null, -32600, "Invalid Request");
                if (!root.TryGetProperty("id", out var requestId))
                {
                    if (method == "notifications/initialized" && state == 1) state = 2;
                    return null;
                }
                if (requestId.ValueKind == JsonValueKind.String) id = requestId.GetString()!;
                else if (requestId.ValueKind == JsonValueKind.Number && requestId.TryGetInt64(out long number)) id = number;
                else return Error(null, -32600, "Invalid request id");
                if (root.TryGetProperty("params", out var p) && p.ValueKind != JsonValueKind.Object)
                    return Error(id, -32602, "Invalid params");
                if (method == "ping") return Success(id, new { });
                if (method == "initialize")
                {
                    if (state != 0) return Error(id, -32600, "Already initialized");
                    var version = Text(p, "protocolVersion");
                    if (version == null) return Error(id, -32602, "Missing protocolVersion");
                    state = 1;
                    return Success(id, new
                    {
                        protocolVersion = Versions.Contains(version) ? version : Versions[0],
                        capabilities = new { tools = new { listChanged = false } },
                        serverInfo = new { name = "TimeLeaf", version = typeof(IntegrationHost).Assembly.GetName().Version?.ToString() ?? "1.0" }
                    });
                }
                if (state != 2) return Error(id, -32002, "Server not initialized");
                if (method == "tools/list") return Success(id, new { tools = new[] { Tool } });
                if (method != "tools/call") return Error(id, -32601, "Method not found");
                if (Text(p, "name") != "usage" || !p.TryGetProperty("arguments", out var args) ||
                    args.ValueKind != JsonValueKind.Object || args.EnumerateObject().Count() != 2 ||
                    !Range(Text(args, "from"), Text(args, "to"), out var start, out var end))
                    return Error(id, -32602, "Expected usage with ISO from < to, at most 366 days");
                try { return Content(id, Encoding.UTF8.GetString(QueryBytes(query, start, end)), false); }
                catch (TooLargeException) { return Content(id, "Result too large; narrow the time range.", true); }
                catch (Exception) { return Content(id, "Usage query failed.", true); }
            }
            catch (JsonException) { return Error(null, -32700, "Parse error"); }
            catch (Exception) { return Error(id, -32603, "Internal error"); }
        }
    }
}
