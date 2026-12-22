using System.Collections.Frozen;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace NoiseTrace.Probe;

/// <summary>The files of the phone page, embedded in this assembly and served from memory. Nothing else is served.</summary>
internal static class StaticContent
{
    private const string Prefix = "NoiseTrace.Probe.wwwroot.";

    internal sealed record Entry(byte[] Body, string ContentType);

    /// <summary>Request path to content. "/" is the page itself.</summary>
    public static FrozenDictionary<string, Entry> Files { get; } = Load();

    private static FrozenDictionary<string, Entry> Load()
    {
        var files = new Dictionary<string, Entry>(StringComparer.Ordinal);
        var assembly = typeof(StaticContent).Assembly;
        foreach (var name in assembly.GetManifestResourceNames())
        {
            if (!name.StartsWith(Prefix, StringComparison.Ordinal)) continue;
            var file = name[Prefix.Length..];
            var type = Path.GetExtension(file) switch
            {
                ".html" => "text/html; charset=utf-8",
                ".css" => "text/css; charset=utf-8",
                ".js" => "text/javascript; charset=utf-8",
                ".json" => "application/json; charset=utf-8",
                ".svg" => "image/svg+xml",
                _ => null,
            };
            if (type is null) continue;
            using var stream = assembly.GetManifestResourceStream(name)!;
            var body = new byte[stream.Length];
            stream.ReadExactly(body);
            files[file == "index.html" ? "/" : "/" + file] = new Entry(body, type);
        }
        return files.ToFrozenDictionary(StringComparer.Ordinal);
    }
}

/// <summary>
/// The HTTPS listener: Kestrel on exactly one IPv4 address, HTTP/1.1 only. Serves the embedded page and one
/// WebSocket endpoint, checks Host and Origin, and knows nothing about sessions.
/// </summary>
internal sealed class ProbeHost : IAsyncDisposable
{
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(3);

    private readonly WebApplication _app;
    private readonly Func<WebSocket, ProbeClientInfo, int, CancellationToken, Task> _onWebSocket;
    private readonly IPAddress _address;
    private volatile string? _origin;
    private string _contentSecurityPolicy = "default-src 'none'";

    private ProbeHost(WebApplication app, IPAddress address, Func<WebSocket, ProbeClientInfo, int, CancellationToken, Task> onWebSocket)
    {
        _app = app;
        _address = address;
        _onWebSocket = onWebSocket;
    }

    /// <summary>The bound port.</summary>
    public int Port { get; private set; }

    /// <summary>https://ip:port as browsers write it (without the port when it is 443).</summary>
    public string Origin => _origin ?? "";

    /// <summary>Binds and starts the listener. Throws <see cref="ProbeServerException"/> when the address or port cannot be bound.</summary>
    /// <param name="onWebSocket">Runs a connection: the socket, the client, the protocol version, "the host is stopping".</param>
    public static async Task<ProbeHost> StartAsync(IPAddress address, int port, X509Certificate2 certificate,
        Func<WebSocket, ProbeClientInfo, int, CancellationToken, Task> onWebSocket, CancellationToken cancellationToken)
    {
        // The empty builder reads no configuration files or environment variables, so nothing can add endpoints.
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { ApplicationName = "NoiseTrace.Probe" });
        builder.Services.AddSingleton<IHostLifetime, PassiveLifetime>();
        builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = StopTimeout);
        builder.WebHost.UseKestrelCore().UseKestrelHttpsConfiguration().ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxConcurrentConnections = 16;
            kestrel.Limits.MaxConcurrentUpgradedConnections = 4;
            kestrel.Limits.MaxRequestBodySize = 0;
            kestrel.Limits.MaxRequestHeadersTotalSize = 8192;
            kestrel.Limits.MaxRequestHeaderCount = 50;
            kestrel.Limits.MaxRequestLineSize = 2048;
            kestrel.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(5);
            kestrel.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(20);
            kestrel.Listen(address, port, listen =>
            {
                listen.Protocols = HttpProtocols.Http1;
                listen.UseHttps(certificate, https =>
                {
                    https.SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13;
                    https.HandshakeTimeout = TimeSpan.FromSeconds(10);
                });
            });
        });

        var app = builder.Build();
        var host = new ProbeHost(app, address, onWebSocket);
        app.UseWebSockets(new WebSocketOptions
        {
            KeepAliveInterval = TimeSpan.FromSeconds(5),
            KeepAliveTimeout = TimeSpan.FromSeconds(15),
        });
        app.Run(host.HandleAsync);

        try
        {
            await app.StartAsync(cancellationToken).ConfigureAwait(false);
            var bound = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            host.Port = new Uri(bound).Port;
            var authority = host.Port == 443 ? address.ToString() : $"{address}:{host.Port}";
            host._contentSecurityPolicy =
                $"default-src 'self'; connect-src 'self' wss://{authority}; object-src 'none'; base-uri 'none'; " +
                "form-action 'none'; frame-ancestors 'none'";
            host._origin = "https://" + authority; // last: requests are refused until this is set
            return host;
        }
        catch (Exception ex)
        {
            await app.DisposeAsync().ConfigureAwait(false);
            if (ex is OperationCanceledException) throw;
            var reason = Classify(ex);
            if (reason is null) throw;
            throw new ProbeServerException(reason.Value, $"Could not listen on {address}:{port}: {ex.Message}", ex);
        }
    }

    /// <summary>Stops accepting, ends open requests (bounded) and releases the port.</summary>
    public async ValueTask DisposeAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(StopTimeout);
            await _app.StopAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        await _app.DisposeAsync().ConfigureAwait(false);
    }

    private static ProbeErrorReason? Classify(Exception exception)
    {
        for (Exception? e = exception; e is not null; e = e.InnerException)
        {
            switch (e)
            {
                case AddressInUseException:
                case SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse }:
                    return ProbeErrorReason.PortInUse;
                case SocketException:
                    return ProbeErrorReason.AddressUnavailable;
            }
        }
        return null;
    }

    private async Task HandleAsync(HttpContext context)
    {
        var request = context.Request;
        var response = context.Response;
        var origin = _origin;

        var headers = response.Headers;
        headers.ContentSecurityPolicy = _contentSecurityPolicy;
        headers.XContentTypeOptions = "nosniff";
        headers.CacheControl = "no-store";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        headers["Cross-Origin-Resource-Policy"] = "same-origin";
        headers["Permissions-Policy"] = "microphone=(self), screen-wake-lock=(self), camera=(), geolocation=()";

        // DNS rebinding guard: only the literal address that is bound is a valid host.
        if (origin is null || !string.Equals(request.Host.Host, _address.ToString(), StringComparison.Ordinal) ||
            (request.Host.Port ?? 443) != Port)
        {
            response.StatusCode = StatusCodes.Status421MisdirectedRequest;
            return;
        }

        if (request.Path == ProbeProtocol.WebSocketPath)
        {
            await HandleWebSocketAsync(context, origin).ConfigureAwait(false);
            return;
        }

        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
        {
            headers.Allow = "GET, HEAD";
            response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            return;
        }
        if (!StaticContent.Files.TryGetValue(request.Path.Value ?? "", out var file))
        {
            response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        response.ContentType = file.ContentType;
        response.ContentLength = file.Body.Length;
        if (HttpMethods.IsGet(request.Method))
            await response.Body.WriteAsync(file.Body, context.RequestAborted).ConfigureAwait(false);
    }

    private async Task HandleWebSocketAsync(HttpContext context, string origin)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status426UpgradeRequired;
            return;
        }
        var origins = context.Request.Headers.Origin;
        if (origins.Count != 1 || !string.Equals(origins[0], origin, StringComparison.Ordinal))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        var requested = context.WebSockets.WebSocketRequestedProtocols;
        var version = requested.Contains(ProbeProtocol.NativeSubProtocol) ? ProbeProtocol.NativeVersion
            : requested.Contains(ProbeProtocol.SubProtocol) ? ProbeProtocol.Version : 0;
        if (version == 0)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var client = UserAgents.Describe(context.Request.Headers.UserAgent.ToString(),
            context.Connection.RemoteIpAddress?.ToString() ?? "");
        using var socket = await context.WebSockets.AcceptWebSocketAsync(
            version == ProbeProtocol.NativeVersion ? ProbeProtocol.NativeSubProtocol : ProbeProtocol.SubProtocol).ConfigureAwait(false);
        await _onWebSocket(socket, client, version, _app.Lifetime.ApplicationStopping).ConfigureAwait(false);
    }

    /// <summary>Replaces the console lifetime, which would otherwise take over Ctrl+C of the desktop process.</summary>
    private sealed class PassiveLifetime : IHostLifetime
    {
        public Task WaitForStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}

/// <summary>Coarse User-Agent parsing for display. The header is supplied by the phone and proves nothing.</summary>
internal static partial class UserAgents
{
    private const int MaxLength = 256;

    public static ProbeClientInfo Describe(string userAgent, string remoteAddress)
    {
        var ua = userAgent.Length > MaxLength ? userAgent[..MaxLength] : userAgent;
        var (family, version) = Identify(ua);
        return new ProbeClientInfo
        {
            Browser = family,
            BrowserVersion = version,
            Platform = PlatformOf(ua),
            UserAgent = ua,
            RemoteAddress = remoteAddress,
        };
    }

    private static (ProbeBrowserFamily, string?) Identify(string ua)
    {
        if (ua.Length == 0) return (ProbeBrowserFamily.Unknown, null);
        var app = NativeAppVersion().Match(ua);
        if (app.Success) return (ProbeBrowserFamily.NativeApp, app.Groups[1].Value);
        // Order matters: Chromium derivatives all mention Chrome and Safari as well.
        ReadOnlySpan<(string Token, ProbeBrowserFamily Family)> tokens =
        [
            ("SamsungBrowser/", ProbeBrowserFamily.SamsungInternet),
            ("EdgA/", ProbeBrowserFamily.Edge),
            ("EdgiOS/", ProbeBrowserFamily.Edge),
            ("Edg/", ProbeBrowserFamily.Edge),
            ("OPR/", ProbeBrowserFamily.Opera),
            ("Firefox/", ProbeBrowserFamily.Firefox),
            ("FxiOS/", ProbeBrowserFamily.Firefox),
            ("CriOS/", ProbeBrowserFamily.Chrome),
            ("Chrome/", ProbeBrowserFamily.Chrome),
        ];
        foreach (var (token, family) in tokens)
        {
            var at = ua.IndexOf(token, StringComparison.Ordinal);
            if (at >= 0) return (family, LeadingDigits(ua.AsSpan(at + token.Length)));
        }
        var safari = SafariVersion().Match(ua);
        if (safari.Success) return (ProbeBrowserFamily.Safari, safari.Groups[1].Value);
        return (ua.StartsWith("Mozilla/", StringComparison.Ordinal) ? ProbeBrowserFamily.Unknown : ProbeBrowserFamily.Other, null);
    }

    private static string PlatformOf(string ua)
    {
        if (ua.Contains("Android", StringComparison.Ordinal)) return "Android";
        if (ua.Contains("iPhone", StringComparison.Ordinal) || ua.Contains("iPad", StringComparison.Ordinal)) return "iOS";
        if (ua.Contains("Windows", StringComparison.Ordinal)) return "Windows";
        if (ua.Contains("Mac OS X", StringComparison.Ordinal)) return "macOS";
        return ua.Contains("Linux", StringComparison.Ordinal) ? "Linux" : "Other";
    }

    private static string? LeadingDigits(ReadOnlySpan<char> text)
    {
        var length = 0;
        while (length < text.Length && char.IsAsciiDigit(text[length])) length++;
        return length == 0 ? null : text[..length].ToString();
    }

    [GeneratedRegex(@"^NoiseTraceProbe/([\d.]{1,16})")]
    private static partial Regex NativeAppVersion();

    [GeneratedRegex(@"Version/(\d+)[\d.]* (?:Mobile/\S+ )?Safari/")]
    private static partial Regex SafariVersion();
}
