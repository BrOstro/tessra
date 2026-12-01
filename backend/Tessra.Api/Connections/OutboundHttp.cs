using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Reflection;
using Microsoft.Extensions.Options;
using Tessra.Api.Configuration;
using Tessra.Plugins.Connections;

namespace Tessra.Api.Connections;

/// <param name="AllowPrivate">The request may reach private, loopback and link-local addresses.</param>
/// <param name="Timeout">For the whole request, reading the response included.</param>
/// <param name="Origins">The only origins requests and redirects may go to, or empty for any the rules allow.</param>
/// <param name="Usage">Counts and limits the requests, for a connection's client.</param>
/// <param name="BeforeSend">Runs right before each request goes out, after the checks and usage limits.</param>
public sealed record OutboundPolicy(
    bool AllowPrivate,
    TimeSpan Timeout,
    int MaxRequestBytes = OutboundHttp.MaxRequestBytes,
    IReadOnlyList<Uri>? Origins = null,
    DelegatingHandler? Usage = null,
    Func<CancellationToken, Task>? BeforeSend = null);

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
    private readonly HashSet<string> _allowedHosts;

    public OutboundHttp(IOptions<TessraOptions> options)
    {
        var outbound = options.Value.Outbound;
        var allowed = new HashSet<string>(outbound.AllowedHosts.Select(h => h.Trim().TrimEnd('.')), StringComparer.OrdinalIgnoreCase);
        _allowPrivate = outbound.AllowPrivateNetworks;
        _allowedHosts = allowed;
        _public = Primary(false, allowed);
        _private = Primary(true, allowed);
    }

    public HttpClient Create(OutboundPolicy policy)
    {
        HttpMessageHandler inner = new Shared(policy.AllowPrivate || _allowPrivate ? _private : _public);
        if (policy.BeforeSend is { } before)
        {
            inner = new BeforeSendHandler(before) { InnerHandler = inner };
        }
        if (policy.Usage is { } usage)
        {
            usage.InnerHandler = inner;
            inner = usage;
        }
        var guard = new GuardHandler(policy) { InnerHandler = inner };
        return new HttpClient(guard, disposeHandler: true) { Timeout = policy.Timeout, MaxResponseContentBufferSize = MaxResponseBytes };
    }

    /// <summary>
    /// Opens a connection to the address under the same rules, with TLS for https, and closes it without sending
    /// anything. For connection tests where any request could make a receiver act.
    /// </summary>
    public async Task ReachAsync(OutboundPolicy policy, Uri address, CancellationToken ct)
    {
        GuardHandler.Check(address, policy.Origins);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(policy.Timeout);
        try
        {
            var allowPrivate = policy.AllowPrivate || _allowPrivate;
            await using var stream = await ConnectAsync(address.IdnHost, address.Port, allowPrivate, _allowedHosts, limit.Token);
            if (address.Scheme == Uri.UriSchemeHttps)
            {
                await using var tls = new System.Net.Security.SslStream(stream);
                await tls.AuthenticateAsClientAsync(new System.Net.Security.SslClientAuthenticationOptions { TargetHost = address.IdnHost }, limit.Token);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException();
        }
        catch (Exception e) when (e is SocketException or System.Security.Authentication.AuthenticationException or IOException)
        {
            throw new HttpRequestException(HttpRequestError.ConnectionError, e.Message, e);
        }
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
        ConnectCallback = async (context, ct) => await ConnectAsync(context.DnsEndPoint.Host, context.DnsEndPoint.Port, allowPrivate, allowedHosts, ct),
    };

    /// <summary>Resolves the host and connects only to an address the rules permit, checked on every connect.</summary>
    private static async Task<Stream> ConnectAsync(string hostName, int port, bool allowPrivate, HashSet<string> allowedHosts, CancellationToken ct)
    {
        var host = hostName.TrimEnd('.');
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
                await socket.ConnectAsync(new IPEndPoint(address, port), ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException e)
            {
                socket.Dispose();
                last = e;
            }
        }
        throw last!;
    }

    /// <summary>Checks each hop's address, follows redirects itself, and limits sizes.</summary>
    private sealed class GuardHandler(OutboundPolicy policy) : DelegatingHandler
    {
        private static readonly HashSet<string> KeptAcrossOrigins = new(StringComparer.OrdinalIgnoreCase) { "Accept", "Accept-Language", "Accept-Encoding", "User-Agent" };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var deadline = new CancellationTokenSource(policy.Timeout);
            try
            {
                var response = await SendGuardedAsync(request, ct);
                var limited = await LimitAsync(response, deadline, ct);
                deadline = null;
                return limited;
            }
            finally
            {
                deadline?.Dispose();
            }
        }

        private async Task<HttpResponseMessage> SendGuardedAsync(HttpRequestMessage request, CancellationToken ct)
        {
            byte[]? body = null;
            HttpContentHeaders? contentHeaders = null;
            if (request.Content is not null)
            {
                if (request.Content.Headers.ContentLength > policy.MaxRequestBytes)
                {
                    throw TooLarge();
                }
                body = await ReadLimitedAsync(request.Content, policy.MaxRequestBytes, ct);
                contentHeaders = request.Content.Headers;
            }
            var current = request;
            for (var hop = 0; ; hop++)
            {
                Check(current.RequestUri, policy.Origins);
                current.Headers.UserAgent.Clear();
                current.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
                if (body is not null)
                {
                    current.Content = Content(body, contentHeaders!);
                }
                var response = await base.SendAsync(current, ct);
                if (!IsRedirect(response.StatusCode) || response.Headers.Location is not { } location)
                {
                    return response;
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

        public static void Check(Uri? uri, IReadOnlyList<Uri>? origins)
        {
            if (uri is not { IsAbsoluteUri: true } || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                throw new OutboundBlockedException("Tessra only sends requests to http and https addresses.");
            }
            if (!string.IsNullOrEmpty(uri.UserInfo))
            {
                throw new OutboundBlockedException("Addresses with a user name or password in them aren't allowed. Use the connection's credentials instead.");
            }
            if (origins is { Count: > 0 } && !origins.Any(o => Uri.Compare(o, uri, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0))
            {
                throw new OutboundBlockedException($"This connection only sends to {string.Join(", ", origins.Select(o => o.Host).Distinct())}, not {uri.Host}.");
            }
        }

        private static async Task<byte[]> ReadLimitedAsync(HttpContent content, int max, CancellationToken ct)
        {
            await using var stream = await content.ReadAsStreamAsync(ct);
            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            int read;
            while ((read = await stream.ReadAsync(chunk, ct)) > 0)
            {
                if (buffer.Length + read > max)
                {
                    throw new OutboundLimitException($"Requests to this connection may be at most {Size(max)}.", request: true);
                }
                buffer.Write(chunk, 0, read);
            }
            return buffer.ToArray();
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

        private static async Task<HttpResponseMessage> LimitAsync(HttpResponseMessage response, CancellationTokenSource deadline, CancellationToken ct)
        {
            if (response.Content.Headers.ContentLength > MaxResponseBytes)
            {
                response.Dispose();
                throw new OutboundLimitException($"The service's response is larger than {MaxResponseBytes / 1024} KiB.");
            }
            var inner = await response.Content.ReadAsStreamAsync(ct);
            var limited = new StreamContent(new LimitedStream(inner, MaxResponseBytes, deadline));
            foreach (var header in response.Content.Headers)
            {
                limited.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
            response.Content = limited;
            return response;
        }

        private OutboundLimitException TooLarge() => new($"Requests to this connection may be at most {Size(policy.MaxRequestBytes)}.", request: true);

        private static string Size(int bytes) => bytes >= 1024 * 1024 ? $"{bytes / (1024 * 1024)} MiB" : $"{bytes / 1024} KiB";
    }

    private sealed class BeforeSendHandler(Func<CancellationToken, Task> before) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await before(ct);
            return await base.SendAsync(request, ct);
        }
    }

    /// <summary>Keeps the pooled handler alive when a client is disposed.</summary>
    private sealed class Shared(HttpMessageHandler pooled) : DelegatingHandler(pooled)
    {
        protected override void Dispose(bool disposing)
        {
        }
    }

    /// <summary>Limits a response body's size, and the time to read it to what is left of the request's timeout.</summary>
    private sealed class LimitedStream(Stream inner, long max, CancellationTokenSource deadline) : Stream
    {
        private long _read;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _read; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
            try
            {
                return Count(await inner.ReadAsync(buffer, linked.Token));
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                throw new TimeoutException("The service didn't finish answering in time.");
            }
        }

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
                deadline.Dispose();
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
