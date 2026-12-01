using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using Tessra.Plugins.Workflows;

namespace Tessra.Plugins.Connections;

// Experimental version 1 of the connection contract (docs/workflows.md, Connections). It may change before 1.0.

/// <summary>
/// A kind of outside service that nodes ask for, such as <c>notify</c> or <c>ai.chat</c>. Capabilities are versioned
/// on their own: a breaking change to the client interface is a new <see cref="Version"/>, registered next to the old
/// one, so nodes and connection types move over independently.
/// </summary>
public abstract class Capability
{
    /// <summary>Core capabilities have short ids (<c>notify</c>); a plugin's own start with its plugin id.</summary>
    public abstract string Id { get; }

    /// <summary>The major version of the client interface.</summary>
    public abstract int Version { get; }

    public abstract string Name { get; }

    /// <summary>The interface a connection's client implements for this capability.</summary>
    public abstract Type ClientType { get; }

    /// <summary>Optional abilities a connection may or may not have, such as image input for a chat model.</summary>
    public virtual IReadOnlyList<CapabilityFeature> Features => [];

    public string Key => $"{Id}@{Version}";
}

public abstract class Capability<TClient> : Capability
    where TClient : class
{
    public sealed override Type ClientType => typeof(TClient);
}

public sealed record CapabilityFeature(string Id, string Name, string Description = "");

/// <summary>A capability a connection type implements, and the features it can offer.</summary>
public sealed record ProvidedCapability(string Id, int Version, IReadOnlyList<string>? Features = null);

/// <summary>Describes a connection type. Like node descriptors, these are data: forms and validation come from them.</summary>
public abstract class ConnectionTypeDescriptor
{
    /// <summary>Lowercase and dot-separated, starting with the plugin id.</summary>
    public abstract string Id { get; }

    public abstract string Name { get; }

    public virtual string Description => "";

    /// <summary>A Lucide icon name.</summary>
    public virtual string Icon => "i-lucide-plug";

    public abstract IReadOnlyList<ProvidedCapability> Provides { get; }

    /// <summary>How long one request may take. At most 5 minutes.</summary>
    public virtual TimeSpan Timeout => TimeSpan.FromSeconds(10);

    /// <summary>A record whose properties are the connection's settings. Mark secrets with <see cref="SecretAttribute"/>.</summary>
    public abstract Type SettingsType { get; }

    /// <summary>The address requests go to, shown to the user and used to tell local from remote. Never include secrets.</summary>
    public abstract Uri? Endpoint(object settings);

    /// <summary>The features a connection with these settings provides, by capability id. All the declared ones unless overridden.</summary>
    public abstract IReadOnlyDictionary<string, IReadOnlyList<string>> Features(object settings);
}

public abstract class ConnectionTypeDescriptor<TSettings> : ConnectionTypeDescriptor
    where TSettings : class
{
    public sealed override Type SettingsType => typeof(TSettings);

    public sealed override Uri? Endpoint(object settings) => EndpointOf((TSettings)settings);

    public sealed override IReadOnlyDictionary<string, IReadOnlyList<string>> Features(object settings) => FeaturesOf((TSettings)settings);

    protected abstract Uri? EndpointOf(TSettings settings);

    protected virtual IReadOnlyDictionary<string, IReadOnlyList<string>> FeaturesOf(TSettings settings) =>
        Provides.ToDictionary(p => p.Id, p => p.Features ?? []);
}

/// <summary>Marker for <see cref="IConnectionType{TSettings}"/>.</summary>
public interface IConnectionType;

/// <summary>The implementation of a connection type. Resolved from the step's (or the test's) dependency injection scope.</summary>
public interface IConnectionType<TSettings> : IConnectionType
    where TSettings : class
{
    /// <summary>A client for <paramref name="capability"/>, implementing its <see cref="Capability.ClientType"/>.</summary>
    object CreateClient(ConnectionContext<TSettings> connection, Capability capability);

    /// <summary>Checks the connection without changing anything outside. Report each part with <see cref="ConnectionChecks"/>.</summary>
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

    /// <summary>The features this connection provides, by capability id.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<string>> Features { get; init; }

    /// <summary>
    /// Applies the outbound rules, the type's timeout and the connection's usage limits, and counts every request,
    /// retries and probes included.
    /// </summary>
    public required HttpClient Http { get; init; }

    public required IConnectionUsage Usage { get; init; }

    public bool Has(string capability, string feature) => Features.TryGetValue(capability, out var f) && f.Contains(feature);
}

/// <summary>Usage a client reports beyond the request count, which is kept automatically.</summary>
public interface IConnectionUsage
{
    /// <summary>Tokens the provider reported for one request. Pass null for a count the provider didn't report; it is shown as unknown, not zero.</summary>
    void ReportTokens(int? input, int? output);
}

public sealed record ConnectionTestResult(IReadOnlyList<ConnectionCheck> Checks, IReadOnlyDictionary<string, IReadOnlyList<string>>? DetectedFeatures = null)
{
    public bool Passed => Checks.All(c => c.Status != CheckStatus.Failed);
}

public sealed record ConnectionCheck(string Id, string Name, CheckStatus Status, string? Message = null);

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

    /// <summary>One capability feature works.</summary>
    public static string Feature(string id) => $"feature:{id}";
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
}

public sealed record ConnectionRef(Guid Id);

/// <summary>Resolves connections for a step. Checks the owner's access, the capability, features and usage limits.</summary>
public interface IWorkflowConnections
{
    /// <summary>
    /// A client for the connection's <typeparamref name="TClient"/> capability. Fails with <c>connection_unavailable</c>
    /// or <c>connection_missing_feature</c>.
    /// </summary>
    Task<TClient> GetAsync<TClient>(ConnectionRef connection, CancellationToken ct)
        where TClient : class;

    /// <summary>The features the connection provides for <paramref name="capability"/> right now.</summary>
    Task<IReadOnlyList<string>> FeaturesAsync(ConnectionRef connection, string capability, CancellationToken ct);
}

/// <summary>Maps outbound failures to the same step errors for every plugin (docs/workflows.md, Retries).</summary>
public static class Outbound
{
    /// <summary>Throws the matching step error when the response isn't a success.</summary>
    public static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }
        var status = (int)response.StatusCode;
        if (status == 429 || status == 503 && response.Headers.RetryAfter is not null)
        {
            throw new RetryLaterException("provider_throttled", $"The service asked to slow down ({status}).", RetryAt(response.Headers.RetryAfter));
        }
        var detail = await ReadDetailAsync(response, ct);
        throw status switch
        {
            401 or 403 => new NodeException("connection_auth_failed", $"The service refused the credentials ({status}).{detail}"),
            >= 500 => new NodeException("provider_error", $"The service failed ({status}).{detail}", retryable: true) { Uncertain = true },
            _ => new NodeException("provider_rejected", $"The service rejected the request ({status}).{detail}"),
        };
    }

    /// <summary>The step error for an exception from sending a request, or null when it isn't a network failure.</summary>
    public static NodeException? Failure(Exception e, CancellationToken ct)
    {
        for (var inner = e; inner is not null; inner = inner.InnerException)
        {
            switch (inner)
            {
                case OutboundBlockedException b:
                    return new NodeException("outbound_blocked", b.Message);
                case OutboundLimitException l:
                    return new NodeException("response_too_large", l.Message);
            }
        }
        return e switch
        {
            TaskCanceledException when !ct.IsCancellationRequested => new NodeException("connection_timeout", "The service didn't answer in time.", retryable: true) { Uncertain = true },
            HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError } h
                => new NodeException("connection_unreachable", $"Couldn't connect to the service: {h.Message}", retryable: true),
            HttpRequestException h => new NodeException("connection_unreachable", $"The connection to the service failed: {h.Message}", retryable: true) { Uncertain = true },
            IOException or SocketException => new NodeException("connection_unreachable", "The connection to the service failed.", retryable: true) { Uncertain = true },
            _ => null,
        };
    }

    /// <summary>Sends the request and maps failures with <see cref="Failure"/> and <see cref="EnsureSuccessAsync"/>.</summary>
    public static async Task<HttpResponseMessage> SendAsync(HttpClient http, HttpRequestMessage request, CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, ct);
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

    /// <summary>The response as JSON when it is JSON, otherwise its text, reading at most <paramref name="maxBytes"/>.</summary>
    public static async Task<System.Text.Json.Nodes.JsonNode?> ReadBodyAsync(HttpResponseMessage response, int maxBytes, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[maxBytes];
        var read = 0;
        while (read < maxBytes && await stream.ReadAsync(buffer.AsMemory(read, maxBytes - read), ct) is var n and > 0)
        {
            read += n;
        }
        if (read == 0)
        {
            return null;
        }
        var text = System.Text.Encoding.UTF8.GetString(buffer, 0, read);
        if (response.Content.Headers.ContentType?.MediaType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true)
        {
            try
            {
                return System.Text.Json.Nodes.JsonNode.Parse(text);
            }
            catch (System.Text.Json.JsonException)
            {
            }
        }
        return System.Text.Json.Nodes.JsonValue.Create(text);
    }

    private static DateTime RetryAt(RetryConditionHeaderValue? retryAfter)
    {
        var now = DateTime.UtcNow;
        var at = retryAfter switch
        {
            { Delta: { } delta } => now + delta,
            { Date: { } date } => date.UtcDateTime,
            _ => now + TimeSpan.FromSeconds(30),
        };
        return at < now ? now : at > now + TimeSpan.FromMinutes(5) ? now + TimeSpan.FromMinutes(5) : at;
    }

    private static async Task<string> ReadDetailAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var text = (await response.Content.ReadAsStringAsync(ct)).Trim();
            return text.Length == 0 ? "" : " " + (text.Length > 300 ? text[..300] + "…" : text);
        }
        catch (Exception)
        {
            return "";
        }
    }
}

/// <summary>The outbound rules refused the address, such as a private network address.</summary>
public sealed class OutboundBlockedException(string message) : Exception(message);

/// <summary>A request or response was larger than the outbound limits allow.</summary>
public sealed class OutboundLimitException(string message) : Exception(message);
