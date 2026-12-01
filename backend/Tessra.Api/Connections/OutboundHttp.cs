using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Reflection;
using Microsoft.Extensions.Options;
using Tessra.Api.Configuration;
using Tessra.Plugins.Connections;

namespace Tessra.Api.Connections;

/// <param name="AllowPrivate">The request may reach private, loopback and link-local addresses.</param>
/// <param name="Usage">Counts and limits the requests, for a connection's client.</param>
public sealed record OutboundPolicy(bool AllowPrivate, TimeSpan Timeout, DelegatingHandler? Usage = null);

/// <summary>
/// The only way Tessra sends requests to addresses users choose: nodes, connection tests and worker manifests all use
/// it. It refuses private addresses after DNS and on every connect, follows at most three redirects and checks each,
/// and limits request and response sizes.
/// </summary>
public sealed class OutboundHttp
{
    public const int MaxRedirects = 3;
    public const int MaxRequestBytes = 256 * 1024;
    public const int MaxResponseBytes = 1024 * 1024;
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    public static readonly string UserAgent =
        $"Tessra/{typeof(OutboundHttp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0"}";

    private readonly SocketsHttpHandler _public;
    private readonly SocketsHttpHandler _private;
    private readonly bool _allowPrivate;

    public OutboundHttp(IOptions<TessraOptions> options)
    {
        var outbound = options.Value.Outbound;
        var allowed = new HashSet<string>(outbound.AllowedHosts.Select(h => h.Trim().TrimEnd('.')), StringComparer.OrdinalIgnoreCase);
        _allowPrivate = outbound.AllowPrivateNetworks;
        _public = Primary(false, allowed);
        _private = Primary(true, allowed);
    }

    public HttpClient Create(OutboundPolicy policy)
    {
        HttpMessageHandler handler = new GuardHandler { InnerHandler = policy.AllowPrivate || _allowPrivate ? _private : _public };
        if (policy.Usage is { } usage)
        {
            usage.InnerHandler = handler;
            handler = usage;
        }
        return new HttpClient(handler, disposeHandler: false) { Timeout = policy.Timeout, MaxResponseContentBufferSize = MaxResponseBytes };
    }

    /// <summary>A client for addresses that aren't a connection's, with the default timeout.</summary>
    public HttpClient Create() => Create(new OutboundPolicy(false, DefaultTimeout));

    private static SocketsHttpHandler Primary(bool allowPrivate, HashSet<string> allowedHosts) => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        ConnectCallback = async (context, ct) =>
        {
            var host = context.DnsEndPoint.Host.TrimEnd('.');
            var addresses = IPAddress.TryParse(host.Trim('[', ']'), out var literal) ? [literal] : await Dns.GetHostAddressesAsync(host, ct);
            var listed = allowedHosts.Contains(host);
            var permitted = addresses.Where(a => listed || (allowPrivate ? !AddressRules.IsMetadata(a) : AddressRules.IsPublic(a))).ToList();
            if (permitted.Count == 0)
            {
                throw new OutboundBlockedException($"Tessra doesn't send requests to {host} because it's a private, local or reserved address.");
            }
            Exception? last = null;
            foreach (var address in permitted)
            {
                var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch (SocketException e)
                {
                    socket.Dispose();
                    last = e;
                }
            }
            throw last!;
        },
    };

    /// <summary>Checks each hop's address, follows redirects itself, and limits sizes.</summary>
    private sealed class GuardHandler : DelegatingHandler
    {
        private static readonly HashSet<string> KeptAcrossOrigins = new(StringComparer.OrdinalIgnoreCase) { "Accept", "Accept-Language", "Accept-Encoding", "User-Agent" };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            byte[]? body = null;
            HttpContentHeaders? contentHeaders = null;
            if (request.Content is not null)
            {
                if (request.Content.Headers.ContentLength > MaxRequestBytes)
                {
                    throw TooLarge();
                }
                body = await request.Content.ReadAsByteArrayAsync(ct);
                if (body.Length > MaxRequestBytes)
                {
                    throw TooLarge();
                }
                contentHeaders = request.Content.Headers;
            }
            var current = request;
            for (var hop = 0; ; hop++)
            {
                Check(current.RequestUri);
                current.Headers.UserAgent.Clear();
                current.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
                if (body is not null)
                {
                    current.Content = Content(body, contentHeaders!);
                }
                var response = await base.SendAsync(current, ct);
                if (!IsRedirect(response.StatusCode) || response.Headers.Location is not { } location)
                {
                    return await LimitAsync(response, ct);
                }
                response.Dispose();
                if (hop >= MaxRedirects)
                {
                    throw new OutboundBlockedException($"The service redirected more than {MaxRedirects} times.");
                }
                var target = location.IsAbsoluteUri ? location : new Uri(current.RequestUri!, location);
                if (current.RequestUri!.Scheme == Uri.UriSchemeHttps && target.Scheme == Uri.UriSchemeHttp)
                {
                    throw new OutboundBlockedException("The service redirected from https to http, which Tessra doesn't follow.");
                }
                var method = current.Method;
                if (response.StatusCode == HttpStatusCode.SeeOther || (response.StatusCode is HttpStatusCode.Moved or HttpStatusCode.Found && method == HttpMethod.Post))
                {
                    method = method == HttpMethod.Head ? HttpMethod.Head : HttpMethod.Get;
                    body = null;
                }
                var next = new HttpRequestMessage(method, target) { Version = current.Version };
                var sameOrigin = Uri.Compare(current.RequestUri, target, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;
                foreach (var header in current.Headers)
                {
                    if (sameOrigin || KeptAcrossOrigins.Contains(header.Key))
                    {
                        next.Headers.TryAddWithoutValidation(header.Key, header.Value);
                    }
                }
                current = next;
            }
        }

        private static void Check(Uri? uri)
        {
            if (uri is not { IsAbsoluteUri: true } || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                throw new OutboundBlockedException("Tessra only sends requests to http and https addresses.");
            }
            if (!string.IsNullOrEmpty(uri.UserInfo))
            {
                throw new OutboundBlockedException("Addresses with a user name or password in them aren't allowed. Use the connection's credentials instead.");
            }
        }

        private static ByteArrayContent Content(byte[] body, HttpContentHeaders headers)
        {
            var content = new ByteArrayContent(body);
            foreach (var header in headers.Where(h => !h.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)))
            {
                content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
            return content;
        }

        private static bool IsRedirect(HttpStatusCode status) => status is HttpStatusCode.Moved or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

        private static async Task<HttpResponseMessage> LimitAsync(HttpResponseMessage response, CancellationToken ct)
        {
            if (response.Content.Headers.ContentLength > MaxResponseBytes)
            {
                response.Dispose();
                throw new OutboundLimitException($"The service's response is larger than {MaxResponseBytes / 1024} KiB.");
            }
            var inner = await response.Content.ReadAsStreamAsync(ct);
            var limited = new StreamContent(new LimitedStream(inner, MaxResponseBytes));
            foreach (var header in response.Content.Headers)
            {
                limited.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
            response.Content = limited;
            return response;
        }

        private static OutboundLimitException TooLarge() => new($"Requests may be at most {MaxRequestBytes / 1024} KiB.");
    }

    private sealed class LimitedStream(Stream inner, long max) : Stream
    {
        private long _read;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _read; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => Count(await inner.ReadAsync(buffer, ct));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();

        private int Count(int read)
        {
            _read += read;
            if (_read > max)
            {
                throw new OutboundLimitException($"The service's response is larger than {max / 1024} KiB.");
            }
            return read;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

public static class AddressRules
{
    /// <summary>A routable public address: not private, loopback, link-local, carrier-grade NAT, multicast or reserved.</summary>
    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return !(b[0] is 0 or 10 or 127 or >= 224
                || (b[0] == 100 && b[1] >= 64 && b[1] < 128)
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 172 && b[1] >= 16 && b[1] < 32)
                || (b[0] == 192 && b[1] == 0 && b[2] is 0 or 2)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 198 && b[1] is 18 or 19)
                || (b[0] == 198 && b[1] == 51 && b[2] == 100)
                || (b[0] == 203 && b[1] == 0 && b[2] == 113));
        }
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = address.GetAddressBytes();
            return !(IPAddress.IsLoopback(address) || address.Equals(IPAddress.IPv6None) || address.IsIPv6LinkLocal || address.IsIPv6SiteLocal
                || address.IsIPv6Multicast || (b[0] & 0xfe) == 0xfc || (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0d && b[3] == 0xb8)
                || (b[0] == 0 && b[1] == 0x64 && b[2] == 0xff && b[3] == 0x9b));
        }
        return false;
    }

    /// <summary>Link-local and cloud metadata addresses, refused even where private networks are allowed.</summary>
    public static bool IsMetadata(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }
        var b = address.GetAddressBytes();
        return address.AddressFamily == AddressFamily.InterNetwork
            ? b[0] == 169 && b[1] == 254
            : address.IsIPv6LinkLocal || address.Equals(IPAddress.Parse("fd00:ec2::254"));
    }
}
