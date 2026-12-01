using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Tessra.Plugins.Workflows;

namespace Tessra.Plugins.Connections;

// Experimental version 1 of the connection contract (docs/plugins.md, Connections). It may change before 1.0.
//
// Lifetimes and ownership:
// - An IConnectionType implementation is resolved from the step's (or the test's) dependency injection scope.
// - A client returned by CreateClient belongs to one step or one test. Tessra disposes it, and its HttpClient, when
//   the step ends; implement IDisposable or IAsyncDisposable if it holds anything. Never cache clients or HttpClients:
//   settings, secrets and limits can change between steps.
// - ConnectionContext.Http shares Tessra's pooled connections. Don't dispose it and don't change its defaults.
// - A client creates and disposes its own HttpRequestMessage and HttpResponseMessage. Request values passed in by a
//   node (bodies, attachments) are read-only; a client opens their streams itself and disposes each one it opens.
// - Responses returned to nodes are fully read, immutable values. Nothing returned may hold a stream or a connection.

/// <summary>
/// A kind of outside service that nodes ask for, such as <c>notify</c> or <c>ai.chat</c>. Capabilities are versioned
/// on their own: a breaking change to the client interface is a new <see cref="Version"/>, registered next to the old
/// one, so nodes and connection types move over independently. Everything is keyed by <see cref="Key"/>.
/// </summary>
public abstract class Capability
{
    /// <summary>Core capabilities have short ids (<c>notify</c>); a plugin's own start with its plugin id.</summary>
    public abstract string Id { get; }

    /// <summary>The major version of the client interface, from 1.</summary>
    public abstract int Version { get; }

    public abstract string Name { get; }

    /// <summary>The interface a connection's client implements for this capability.</summary>
    public abstract Type ClientType { get; }

    /// <summary>Optional abilities a connection may or may not have, such as image input for a chat model.</summary>
    public virtual IReadOnlyList<CapabilityFeature> Features => [];

    /// <summary>The versioned identity, <c>id@version</c>, such as <c>notify@1</c>.</summary>
    public string Key => KeyOf(Id, Version);

    /// <summary>True when <see cref="SendTestAsync"/> is implemented.</summary>
    public virtual bool CanSendTest => false;

    /// <summary>
    /// Sends one harmless message through <paramref name="client"/>, only when the user asks for it. Returns what
    /// happened, for the user. Testing a connection never calls this.
    /// </summary>
    public virtual Task<string> SendTestAsync(object client, CancellationToken ct) => throw new NotSupportedException();

    public static string KeyOf(string id, int version) => $"{id}@{version}";
}

public abstract class Capability<TClient> : Capability
    where TClient : class
{
    public sealed override Type ClientType => typeof(TClient);

    public sealed override Task<string> SendTestAsync(object client, CancellationToken ct) => SendTestAsync((TClient)client, ct);

    protected virtual Task<string> SendTestAsync(TClient client, CancellationToken ct) => throw new NotSupportedException();
}

public sealed record CapabilityFeature(string Id, string Name, string Description = "");

/// <summary>A capability a connection type implements, and the features it can offer.</summary>
public sealed record ProvidedCapability(string Id, int Version, IReadOnlyList<string>? Features = null)
{
    public string Key => Capability.KeyOf(Id, Version);
}

/// <summary>Describes a connection type. Like node descriptors, these are data: forms and validation come from them.</summary>
public abstract class ConnectionTypeDescriptor
{
    public const int DefaultMaxRequestBytes = 256 * 1024;

    /// <summary>Lowercase and dot-separated, starting with the plugin id.</summary>
    public abstract string Id { get; }

    public abstract string Name { get; }

    public virtual string Description => "";

    /// <summary>A Lucide icon name.</summary>
    public virtual string Icon => "i-lucide-plug";

    public abstract IReadOnlyList<ProvidedCapability> Provides { get; }

    /// <summary>How long one request may take, including reading its response. At most 5 minutes.</summary>
    public virtual TimeSpan Timeout => TimeSpan.FromSeconds(10);

    /// <summary>The largest request body a client may send. At most 32 MiB.</summary>
    public virtual int MaxRequestBytes => DefaultMaxRequestBytes;

    /// <summary>
    /// The version of the settings record, from 1. Raise it when stored settings need changing to bind, and handle
    /// the older versions in <see cref="MigrateSettings"/>. Independent of capability versions.
    /// </summary>
    public virtual int SettingsVersion => 1;

    /// <summary>A record whose properties are the connection's settings. Mark secrets with <see cref="SecretAttribute"/>.</summary>
    public abstract Type SettingsType { get; }

    /// <summary>
    /// Stored settings (secrets included, as plain values) from <paramref name="fromVersion"/> brought up to
    /// <see cref="SettingsVersion"/>. Tessra stores the result. Return null when they can't be migrated; the user
    /// is then asked to set the connection up again.
    /// </summary>
    public virtual JsonObject? MigrateSettings(int fromVersion, JsonObject settings) => null;

    /// <summary>The address requests go to, shown to the user and used to tell local from remote. Never include secrets.</summary>
    public abstract Uri? Endpoint(object settings);

    /// <summary>
    /// The only origins (scheme, host and port) the connection may send to, on every request and redirect, on top
    /// of the outbound rules. By default the endpoint's origin. Empty means any address the outbound rules allow.
    /// </summary>
    public abstract IReadOnlyList<Uri> Origins(object settings);

    /// <summary>The features a connection with these settings provides, by capability key. All the declared ones unless overridden.</summary>
    public abstract IReadOnlyDictionary<string, IReadOnlyList<string>> Features(object settings);
}

public abstract class ConnectionTypeDescriptor<TSettings> : ConnectionTypeDescriptor
    where TSettings : class
{
    public sealed override Type SettingsType => typeof(TSettings);

    public sealed override Uri? Endpoint(object settings) => EndpointOf((TSettings)settings);

    public sealed override IReadOnlyList<Uri> Origins(object settings) => OriginsOf((TSettings)settings);

    public sealed override IReadOnlyDictionary<string, IReadOnlyList<string>> Features(object settings) => FeaturesOf((TSettings)settings);

    protected abstract Uri? EndpointOf(TSettings settings);

    protected virtual IReadOnlyList<Uri> OriginsOf(TSettings settings) => EndpointOf(settings) is { } endpoint ? [new Uri(endpoint.GetLeftPart(UriPartial.Authority))] : [];

    protected virtual IReadOnlyDictionary<string, IReadOnlyList<string>> FeaturesOf(TSettings settings) =>
        Provides.ToDictionary(p => p.Key, p => p.Features ?? []);
}

/// <summary>Marker for <see cref="IConnectionType{TSettings}"/>.</summary>
public interface IConnectionType;

/// <summary>The implementation of a connection type. Resolved from the step's (or the test's) dependency injection scope.</summary>
public interface IConnectionType<TSettings> : IConnectionType
    where TSettings : class
{
    /// <summary>A new client for <paramref name="capability"/>, implementing its <see cref="Capability.ClientType"/>.</summary>
    object CreateClient(ConnectionContext<TSettings> connection, Capability capability);

    /// <summary>
    /// Checks the connection without changing anything outside: no messages, no deliveries, nothing a receiver could
    /// act on. Use <see cref="ConnectionContext{TSettings}.ReachAsync"/> when a request could do that. Report each part
    /// with <see cref="ConnectionChecks"/>.
    /// </summary>
    Task<ConnectionTestResult> TestAsync(ConnectionContext<TSettings> connection, CancellationToken ct);
}

/// <summary>What a connection type's client gets: the decrypted settings and the only route to the network.</summary>
public sealed class ConnectionContext<TSettings>
    where TSettings : class
{
    public required Guid Id { get; init; }

    public required int Revision { get; init; }

    public required string Name { get; init; }

    /// <summary>With secrets decrypted. Never put them in outputs, logs or exception messages.</summary>
    public required TSettings Settings { get; init; }

    /// <summary>The features this connection provides, by capability key.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<string>> Features { get; init; }

    /// <summary>
    /// Applies the outbound rules, the connection's origins, the type's timeout and request size, and the connection's
    /// usage limits, and counts every request, retries and probes included. Owned by Tessra: don't dispose it.
    /// </summary>
    public required HttpClient Http { get; init; }

    public required IConnectionUsage Usage { get; init; }

    /// <summary>Opens a connection to the address (with TLS for https) and closes it without sending a request.</summary>
    public required Func<Uri, CancellationToken, Task> Reach { get; init; }

    public Task ReachAsync(Uri address, CancellationToken ct) => Reach(address, ct);

    public bool Has(Capability capability, string feature) => Features.TryGetValue(capability.Key, out var f) && f.Contains(feature);
}

/// <summary>Usage a client reports beyond the request count, which is kept automatically.</summary>
public interface IConnectionUsage
{
    /// <summary>
    /// Reserves <paramref name="estimate"/> tokens against the connection's daily token budget before a request, and
    /// fails with <c>connection_limit_reached</c> (the step waits) when it doesn't fit. Settle the reservation with the
    /// counts the provider reports. A reservation that is never settled, or settled with an unknown count, stays
    /// charged at the estimate.
    /// </summary>
    Task<ITokenReservation> ReserveTokensAsync(int estimate, CancellationToken ct);
}

public interface ITokenReservation
{
    /// <summary>The provider's counts for the request. Pass null for a count it didn't report; it is shown as unknown, not zero.</summary>
    Task SettleAsync(int? input, int? output, CancellationToken ct);
}

/// <summary>How a connection test went. Only required checks decide whether the connection is verified.</summary>
public enum ConnectionTestStatus
{
    /// <summary>Every required check passed.</summary>
    Passed,

    /// <summary>The required checks passed, with a warning or a failed optional probe.</summary>
    Warning,

    /// <summary>A required check failed.</summary>
    Failed,

    /// <summary>Nothing required was checked, or a required check was skipped. Not a success.</summary>
    Unverified,
}

public sealed record ConnectionTestResult(IReadOnlyList<ConnectionCheck> Checks, IReadOnlyDictionary<string, IReadOnlyList<string>>? DetectedFeatures = null)
{
    public ConnectionTestStatus Status
    {
        get
        {
            var required = Checks.Where(c => !c.Optional).ToList();
            if (required.Any(c => c.Status == CheckStatus.Failed))
            {
                return ConnectionTestStatus.Failed;
            }
            if (required.Count == 0 || required.Any(c => c.Status == CheckStatus.Skipped))
            {
                return ConnectionTestStatus.Unverified;
            }
            return Checks.Any(c => c.Status == CheckStatus.Warning || (c.Optional && c.Status == CheckStatus.Failed))
                ? ConnectionTestStatus.Warning
                : ConnectionTestStatus.Passed;
        }
    }

    public bool Passed => Status is ConnectionTestStatus.Passed or ConnectionTestStatus.Warning;
}

/// <param name="Optional">A capability probe, such as one feature, rather than something the connection needs to work.</param>
public sealed record ConnectionCheck(string Id, string Name, CheckStatus Status, string? Message = null, bool Optional = false);

public enum CheckStatus
{
    Passed,
    Warning,
    Failed,
    Skipped,
}

/// <summary>Standard check ids, so the app can show each part of a connection test the same way for every type.</summary>
public static class ConnectionChecks
{
    /// <summary>The service answered at all.</summary>
    public const string Reachable = "reachable";

    /// <summary>The credentials were accepted.</summary>
    public const string Auth = "auth";

    /// <summary>The configured model or resource exists.</summary>
    public const string Model = "model";

    /// <summary>One feature of one capability works, such as <c>feature:http@1/deduplicates</c>. Optional.</summary>
    public static string Feature(Capability capability, string feature) => Feature(capability.Key, feature);

    public static string Feature(string capabilityKey, string feature) => $"feature:{capabilityKey}/{feature}";
}

/// <summary>A connection setting that is a secret: encrypted at rest, never sent back to the browser, and redacted from records.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class SecretAttribute : Attribute;

/// <summary>A node setting naming a connection that provides <paramref name="capability"/> with every one of <see cref="Features"/>.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class ConnectionAttribute(string capability, int version = 1) : Attribute
{
    public string Capability { get; } = capability;

    public int Version { get; } = version;

    public string[] Features { get; init; } = [];

    public string Key => Connections.Capability.KeyOf(Capability, Version);
}

public sealed record ConnectionRef(Guid Id);

/// <summary>Resolves connections for a step. Checks the owner's access, the capability, features and usage limits.</summary>
public interface IWorkflowConnections
{
    /// <summary>
    /// A new client for the capability whose client interface is <typeparamref name="TClient"/>, which must be the one
    /// the setting naming <paramref name="connection"/> declares. Fails with <c>connection_unavailable</c> or
    /// <c>connection_missing_feature</c>. Tessra disposes it when the step ends.
    /// </summary>
    Task<TClient> GetAsync<TClient>(ConnectionRef connection, CancellationToken ct)
        where TClient : class;

    /// <summary>The features the connection provides right now for the capability whose client is <typeparamref name="TClient"/>.</summary>
    Task<IReadOnlyList<string>> FeaturesAsync<TClient>(ConnectionRef connection, CancellationToken ct)
        where TClient : class;
}

/// <summary>What is known about whether a service acted on a request that failed.</summary>
public enum ExternalOutcome
{
    /// <summary>The request never reached the service: the address was refused, or the connection couldn't be made.</summary>
    NotSent,

    /// <summary>The service answered that it didn't act on it, such as a 4xx status.</summary>
    Rejected,

    /// <summary>The service may have acted: a timeout, a dropped connection, a server error or an unreadable response after sending.</summary>
    Uncertain,
}

/// <summary>
/// Classifies outbound failures the same way for every plugin. It says only what happened to the request; whether the
/// step retries, waits or asks the user is the engine's decision, from the outcome and the node's retry safety.
/// </summary>
public static class Outbound
{
    public const int MaxErrorDetailBytes = 4 * 1024;
    public const int MaxErrorDetailCharacters = 200;

    /// <summary>Throws the classified step error when the response isn't a success.</summary>
    public static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }
        var status = (int)response.StatusCode;
        var detail = await ReadDetailAsync(response, ct);
        throw status switch
        {
            429 => Classified("provider_throttled", $"The service asked to slow down ({status}).", ExternalOutcome.Rejected, RetryAfter(response.Headers.RetryAfter) ?? TimeSpan.FromSeconds(30)),
            401 or 403 => Classified("connection_auth_failed", $"The service refused the credentials ({status}).{detail}", ExternalOutcome.Rejected),
            >= 500 => Classified("provider_error", $"The service failed ({status}).{detail}", ExternalOutcome.Uncertain, RetryAfter(response.Headers.RetryAfter)),
            _ => Classified("provider_rejected", $"The service rejected the request ({status}).{detail}", ExternalOutcome.Rejected),
        };
    }

    /// <summary>The classified step error for an exception from sending a request or reading its response, or null when it isn't one.</summary>
    public static NodeException? Failure(Exception e, CancellationToken ct)
    {
        for (var inner = e; inner is not null; inner = inner.InnerException)
        {
            switch (inner)
            {
                case NodeException { Outcome: not null } classified:
                    return classified;
                case OutboundBlockedException b:
                    return Classified("outbound_blocked", b.Message, ExternalOutcome.NotSent, retryable: false);
                case OutboundLimitException { Request: true } l:
                    return Classified("request_too_large", l.Message, ExternalOutcome.NotSent, retryable: false);
                case OutboundLimitException l:
                    return Classified("response_too_large", l.Message, ExternalOutcome.Uncertain);
                case TimeoutException:
                    return Classified("connection_timeout", "The service didn't finish answering in time.", ExternalOutcome.Uncertain);
            }
        }
        return e switch
        {
            TaskCanceledException when !ct.IsCancellationRequested => Classified("connection_timeout", "The service didn't answer in time.", ExternalOutcome.Uncertain),
            HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError or HttpRequestError.ProxyTunnelError } h
                => Classified("connection_unreachable", $"Couldn't connect to the service: {h.Message}", ExternalOutcome.NotSent),
            HttpRequestException h => Classified("connection_unreachable", $"The connection to the service failed: {h.Message}", ExternalOutcome.Uncertain),
            IOException or SocketException => Classified("connection_unreachable", "The connection to the service failed.", ExternalOutcome.Uncertain),
            _ => null,
        };
    }

    /// <summary>Sends the request and classifies failures with <see cref="Failure"/> and <see cref="EnsureSuccessAsync"/>.</summary>
    public static async Task<HttpResponseMessage> SendAsync(HttpClient http, HttpRequestMessage request, CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (Exception e) when (Failure(e, ct) is { } failure)
        {
            throw failure;
        }
        try
        {
            await EnsureSuccessAsync(response, ct);
        }
        catch
        {
            response.Dispose();
            throw;
        }
        return response;
    }

    /// <summary>
    /// The response body as text, reading at most <paramref name="maxBytes"/>. A longer body fails with
    /// <c>response_too_large</c>; it is never cut.
    /// </summary>
    public static async Task<string> ReadTextAsync(HttpResponseMessage response, int maxBytes, CancellationToken ct)
    {
        var bytes = await ReadBytesAsync(response, maxBytes, ct);
        return Encoding(response).GetString(bytes);
    }

    /// <summary>
    /// The response body as JSON, or null when it is empty. A body over <paramref name="maxBytes"/> fails with
    /// <c>response_too_large</c> and one that isn't valid JSON with <c>provider_invalid_response</c>.
    /// </summary>
    public static async Task<JsonNode?> ReadJsonAsync(HttpResponseMessage response, int maxBytes, CancellationToken ct)
    {
        var bytes = await ReadBytesAsync(response, maxBytes, ct);
        if (bytes.Length == 0)
        {
            return null;
        }
        try
        {
            return JsonNode.Parse(bytes);
        }
        catch (JsonException)
        {
            throw Classified("provider_invalid_response", "The service's answer isn't valid JSON.", ExternalOutcome.Uncertain);
        }
    }

    /// <summary>JSON when the response says it is JSON, otherwise text, under the same rules as <see cref="ReadJsonAsync"/>.</summary>
    public static async Task<JsonNode?> ReadBodyAsync(HttpResponseMessage response, int maxBytes, CancellationToken ct) =>
        IsJson(response.Content.Headers.ContentType)
            ? await ReadJsonAsync(response, maxBytes, ct)
            : await ReadTextAsync(response, maxBytes, ct) is { Length: > 0 } text ? JsonValue.Create(text) : null;

    public static bool IsJson(MediaTypeHeaderValue? type) =>
        type?.MediaType is { } media && (media.Equals("application/json", StringComparison.OrdinalIgnoreCase) || media.EndsWith("+json", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A short, safe excerpt of a provider's error for the user: only a message field from a JSON error, cut to
    /// <see cref="MaxErrorDetailCharacters"/>, without addresses' queries or anything that looks like a key or token.
    /// </summary>
    public static string? Sanitize(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return null;
        }
        var text = string.Join(' ', message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        text = new string([.. text.Where(c => !char.IsControl(c))]);
        text = System.Text.RegularExpressions.Regex.Replace(text, @"(https?://[^\s?#]+)[?#]\S*", "$1?…");
        text = System.Text.RegularExpressions.Regex.Replace(text, @"(?i)\b(bearer|basic|token|key|secret|password)([\s:=""']+)\S+", "$1$2[redacted]");
        text = System.Text.RegularExpressions.Regex.Replace(text, @"[A-Za-z0-9_\-\.]{32,}", "[redacted]");
        return text.Length > MaxErrorDetailCharacters ? text[..MaxErrorDetailCharacters] + "…" : text;
    }

    public static NodeException Classified(string code, string message, ExternalOutcome outcome, TimeSpan? retryAfter = null, bool retryable = true) =>
        new(code, message, retryable && outcome != ExternalOutcome.Rejected) { Outcome = outcome, RetryAfter = retryAfter };

    private static async Task<byte[]> ReadBytesAsync(HttpResponseMessage response, int maxBytes, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength > maxBytes)
        {
            throw new OutboundLimitException($"The service's response is larger than {Size(maxBytes)}.");
        }
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        try
        {
            while ((read = await stream.ReadAsync(chunk, ct)) > 0)
            {
                if (buffer.Length + read > maxBytes)
                {
                    throw new OutboundLimitException($"The service's response is larger than {Size(maxBytes)}.");
                }
                buffer.Write(chunk, 0, read);
            }
        }
        catch (Exception e) when (e is not OutboundLimitException && Failure(e, ct) is { } failure)
        {
            throw failure;
        }
        return buffer.ToArray();
    }

    private static Encoding Encoding(HttpResponseMessage response)
    {
        try
        {
            return response.Content.Headers.ContentType?.CharSet is { Length: > 0 } charset ? System.Text.Encoding.GetEncoding(charset.Trim('"')) : System.Text.Encoding.UTF8;
        }
        catch (ArgumentException)
        {
            return System.Text.Encoding.UTF8;
        }
    }

    private static TimeSpan? RetryAfter(RetryConditionHeaderValue? retryAfter) => retryAfter switch
    {
        { Delta: { } delta } => delta,
        { Date: { } date } => date - DateTimeOffset.UtcNow,
        _ => null,
    };

    private static async Task<string> ReadDetailAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (!IsJson(response.Content.Headers.ContentType))
        {
            return "";
        }
        try
        {
            var json = await ReadJsonAsync(response, MaxErrorDetailBytes, ct);
            var message = Message(json) ?? Message(json?["error"]);
            return Sanitize(message) is { } safe ? " " + safe : "";
        }
        catch (Exception e) when (e is NodeException or OutboundLimitException or IOException or HttpRequestException or TimeoutException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return "";
        }
    }

    private static string? Message(JsonNode? node) => node switch
    {
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        JsonObject o => new[] { "message", "error_description", "detail", "title" }
            .Select(k => o[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null)
            .FirstOrDefault(s => s is not null),
        _ => null,
    };

    private static string Size(int bytes) => bytes >= 1024 * 1024 ? $"{bytes / (1024 * 1024)} MiB" : $"{bytes / 1024} KiB";
}

/// <summary>The outbound rules refused the address, such as a private network address or one outside the connection's origins.</summary>
public sealed class OutboundBlockedException(string message) : Exception(message);

/// <summary>A request or response was larger than the outbound limits allow.</summary>
/// <param name="request">The request was too large, so nothing was sent.</param>
public sealed class OutboundLimitException(string message, bool request = false) : Exception(message)
{
    public bool Request { get; } = request;
}
