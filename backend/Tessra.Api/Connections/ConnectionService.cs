using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Tessra.Api.Data;
using Tessra.Api.Workflows;
using Tessra.Plugins.Connections;
using Tessra.Plugins.Workflows;

namespace Tessra.Api.Connections;

/// <summary>A connection with its settings decrypted and bound, ready to make clients.</summary>
public sealed record ResolvedConnection(
    Connection Entity,
    ConnectionTypeRegistration Type,
    object Settings,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Features,
    IReadOnlyList<string> Secrets,
    Uri? Endpoint,
    bool OwnerIsAdmin);

/// <summary>Stores connections with their secrets encrypted, and creates their clients and tests.</summary>
public sealed class ConnectionService(
    TessraDbContext db,
    ConnectionRegistry registry,
    OutboundHttp outbound,
    ConnectionLimiter limiter,
    IDataProtectionProvider protection,
    IServiceProvider services)
{
    public const string ProtectorPurpose = "Tessra.Connections.v1";
    public static readonly TimeSpan MaxTestDuration = TimeSpan.FromMinutes(2);

    private IDataProtector Protector => protection.CreateProtector(ProtectorPurpose);

    /// <summary>Every setting with secrets in plain text. Never send the result to the browser.</summary>
    public JsonObject Values(Connection connection)
    {
        var values = JsonNode.Parse(connection.Settings) as JsonObject ?? [];
        if (connection.Secrets is { } protectedSecrets && JsonNode.Parse(Protector.Unprotect(protectedSecrets)) is JsonObject secrets)
        {
            foreach (var (key, value) in secrets)
            {
                values[key] = value?.DeepClone();
            }
        }
        return values;
    }

    /// <summary>The settings as the browser sees them: each secret is <c>{"set": true}</c> or <c>{"set": false}</c>.</summary>
    public JsonObject PublicSettings(Connection connection, ConnectionTypeRegistration? type)
    {
        var values = JsonNode.Parse(connection.Settings) as JsonObject ?? [];
        var secrets = connection.Secrets is null ? [] : JsonNode.Parse(Protector.Unprotect(connection.Secrets)) as JsonObject ?? [];
        foreach (var spec in type is null ? [] : registry.Settings(type).Where(s => s.Secret))
        {
            values[spec.Name] = new JsonObject { ["set"] = secrets.ContainsKey(spec.Name) };
        }
        return values;
    }

    /// <summary>
    /// Applies settings from the browser. A secret left out or sent as an empty string keeps the stored one, and a
    /// secret sent as null clears it. Returns the problems, or none once the settings are stored.
    /// </summary>
    public List<ValidationIssue> Apply(Connection connection, ConnectionTypeRegistration type, JsonObject? input)
    {
        var specs = registry.Settings(type);
        var merged = Values(connection);
        var issues = new List<ValidationIssue>();
        foreach (var (key, value) in input ?? [])
        {
            if (specs.FirstOrDefault(s => s.Name == key) is not { } spec)
            {
                issues.Add(ValidationIssue.Error("unknown_setting", $"Unknown setting '{key}'.", null, $"/{key}"));
                continue;
            }
            if (spec.Secret && value is JsonValue v && v.TryGetValue<string>(out var text) && text.Length == 0)
            {
                continue;
            }
            if (spec.Secret && value is JsonObject)
            {
                continue;
            }
            if (value is null)
            {
                merged.Remove(key);
            }
            else
            {
                merged[key] = value.DeepClone();
            }
        }
        if (issues.Count > 0)
        {
            return issues;
        }
        SettingsCheck.Object(specs, merged, "", null, issues, null);
        if (issues.Count > 0)
        {
            return issues;
        }
        object settings;
        Uri? endpoint;
        try
        {
            settings = SettingsBinder.Bind(type.Descriptor.SettingsType, specs, merged);
            endpoint = type.Descriptor.Endpoint(settings);
        }
        catch (Exception e) when (e is NodeException or ArgumentException or FormatException or UriFormatException)
        {
            return [ValidationIssue.Error("connection_settings_invalid", "The settings don't fit this kind of connection.")];
        }
        if (endpoint is not null && (!endpoint.IsAbsoluteUri || endpoint.Scheme is not ("http" or "https")))
        {
            return [ValidationIssue.Error("connection_settings_invalid", "The connection's address must start with http:// or https://.")];
        }
        var plain = new JsonObject();
        var secret = new JsonObject();
        foreach (var spec in specs)
        {
            if (merged.TryGetPropertyValue(spec.Name, out var value))
            {
                (spec.Secret ? secret : plain)[spec.Name] = value?.DeepClone();
            }
        }
        connection.Settings = plain.ToJsonString();
        connection.Secrets = secret.Count == 0 ? null : Protector.Protect(secret.ToJsonString());
        connection.Features = JsonSerializer.Serialize(Declared(type, type.Descriptor.Features(settings)));
        return [];
    }

    public async Task<ResolvedConnection?> FindAsync(Guid ownerId, Guid id, CancellationToken ct)
    {
        var connection = await db.Set<Connection>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == id && c.OwnerId == ownerId, ct);
        return connection is null ? null : await ResolveAsync(connection, ct);
    }

    public async Task<ResolvedConnection?> ResolveAsync(Connection connection, CancellationToken ct)
    {
        if (registry.Type(connection.TypeId) is not { } type)
        {
            return null;
        }
        var values = Values(connection);
        var settings = SettingsBinder.Bind(type.Descriptor.SettingsType, registry.Settings(type), values);
        var admin = await db.Users.AnyAsync(u => u.Id == connection.OwnerId && u.Role == UserRole.Admin, ct);
        return new ResolvedConnection(connection, type, settings, FeaturesOf(connection), SecretsOf(type, values), Endpoint(type, settings), admin);
    }

    public static IReadOnlyDictionary<string, IReadOnlyList<string>> FeaturesOf(Connection connection) =>
        JsonSerializer.Deserialize<Dictionary<string, List<string>>>(connection.Features)?.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)p.Value) ?? [];

    public HttpClient Http(ResolvedConnection connection)
    {
        var c = connection.Entity;
        return outbound.Create(new OutboundPolicy(
            c.AllowPrivateNetwork && connection.OwnerIsAdmin,
            connection.Type.Descriptor.Timeout,
            new UsageHandler(limiter, new ConnectionLimits(c.Id, c.Revision, c.MaxRequestsPerMinute, c.MaxRequestsPerDay, c.MaxConcurrent))));
    }

    public object CreateClient(ResolvedConnection connection, Capability capability, HttpClient http)
    {
        var client = TypedOf(connection).Create(services.GetRequiredService(connection.Type.ImplementationType), Context(connection, http), capability);
        return capability.ClientType.IsInstanceOfType(client)
            ? client
            : throw new InvalidOperationException($"Connection type '{connection.Type.Descriptor.Id}' returned no {capability.ClientType.Name} for '{capability.Key}'.");
    }

    /// <summary>Tests the connection and stores the result. Messages have the connection's secrets removed.</summary>
    public async Task<ConnectionTestResult> TestAsync(Connection entity, ResolvedConnection connection, CancellationToken ct)
    {
        ConnectionTestResult result;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(MaxTestDuration);
        using (var http = Http(connection))
        {
            try
            {
                result = await TypedOf(connection).Test(services.GetRequiredService(connection.Type.ImplementationType), Context(connection, http), limit.Token);
            }
            catch (RetryLaterException e)
            {
                result = new ConnectionTestResult([new ConnectionCheck("limit", "Usage limits", CheckStatus.Failed, e.Message)]);
            }
            catch (NodeException e)
            {
                result = Failed(e);
            }
            catch (Exception e) when (Outbound.Failure(e, limit.Token) is { } failure)
            {
                result = Failed(failure);
            }
        }
        result = new ConnectionTestResult(
            [.. result.Checks.Select(c => c with { Message = c.Message is null ? null : Redactor.Redact(c.Message, connection.Secrets) })],
            result.DetectedFeatures);
        entity.LastTestedAt = DateTime.UtcNow;
        entity.LastTestPassed = result.Passed;
        entity.LastTest = JsonSerializer.Serialize(result.Checks, WorkflowJson.Options);
        if (result.DetectedFeatures is { } detected)
        {
            var features = FeaturesOf(entity).ToDictionary(p => p.Key, p => p.Value);
            foreach (var (capability, found) in Declared(connection.Type, detected))
            {
                features[capability] = found;
            }
            entity.Features = JsonSerializer.Serialize(features);
        }
        return result;
    }

    private static ConnectionTestResult Failed(NodeException e) => new([
        e.Code == "connection_auth_failed"
            ? new ConnectionCheck(ConnectionChecks.Auth, "Credentials", CheckStatus.Failed, e.Message)
            : new ConnectionCheck(ConnectionChecks.Reachable, "Reachable", CheckStatus.Failed, e.Message),
    ]);

    /// <summary>Only the capabilities and features the type declares.</summary>
    private static Dictionary<string, IReadOnlyList<string>> Declared(ConnectionTypeRegistration type, IReadOnlyDictionary<string, IReadOnlyList<string>> features) =>
        type.Descriptor.Provides
            .Where(p => features.ContainsKey(p.Id))
            .ToDictionary(p => p.Id, p => (IReadOnlyList<string>)[.. features[p.Id].Where(f => p.Features?.Contains(f) == true).Distinct()]);

    private static Uri? Endpoint(ConnectionTypeRegistration type, object settings)
    {
        try
        {
            return type.Descriptor.Endpoint(settings);
        }
        catch (Exception e) when (e is ArgumentException or FormatException or UriFormatException)
        {
            return null;
        }
    }

    private List<string> SecretsOf(ConnectionTypeRegistration type, JsonObject values)
    {
        var secrets = new List<string>();
        foreach (var spec in registry.Settings(type).Where(s => s.Secret))
        {
            if (values[spec.Name] is JsonValue v && v.TryGetValue<string>(out var text))
            {
                secrets.AddRange(Redactor.Parts(text));
            }
        }
        return secrets;
    }

    private object Context(ResolvedConnection c, HttpClient http) => TypedOf(c).Context(c, http, new ConnectionUsageReporter(limiter, c.Entity.Id));

    private static ITyped TypedOf(ResolvedConnection c) => (ITyped)Activator.CreateInstance(typeof(Typed<>).MakeGenericType(c.Type.Descriptor.SettingsType))!;

    private interface ITyped
    {
        object Context(ResolvedConnection connection, HttpClient http, IConnectionUsage usage);

        object Create(object implementation, object context, Capability capability);

        Task<ConnectionTestResult> Test(object implementation, object context, CancellationToken ct);
    }

    private sealed class Typed<TSettings> : ITyped
        where TSettings : class
    {
        public object Context(ResolvedConnection connection, HttpClient http, IConnectionUsage usage) => new ConnectionContext<TSettings>
        {
            Id = connection.Entity.Id,
            Revision = connection.Entity.Revision,
            Name = connection.Entity.Name,
            Settings = (TSettings)connection.Settings,
            Features = connection.Features,
            Http = http,
            Usage = usage,
        };

        public object Create(object implementation, object context, Capability capability) =>
            ((IConnectionType<TSettings>)implementation).CreateClient((ConnectionContext<TSettings>)context, capability);

        public Task<ConnectionTestResult> Test(object implementation, object context, CancellationToken ct) =>
            ((IConnectionType<TSettings>)implementation).TestAsync((ConnectionContext<TSettings>)context, ct);
    }
}

/// <summary>Removes secret values from text that may reach a log, an error message or an output.</summary>
public static class Redactor
{
    public const string Mask = "[redacted]";
    private const int MinLength = 6;

    public static string Redact(string text, IReadOnlyCollection<string> secrets)
    {
        foreach (var secret in secrets.OrderByDescending(s => s.Length))
        {
            text = text.Replace(secret, Mask, StringComparison.Ordinal);
        }
        return text;
    }

    /// <summary>The secret, each of its lines, each header value in it, and its URL's path and query, so partial echoes are caught too.</summary>
    public static IEnumerable<string> Parts(string secret)
    {
        var parts = new HashSet<string> { secret };
        foreach (var line in secret.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            parts.Add(line);
            if (line.IndexOf(':') is var colon and > 0 && !line.Contains("://"))
            {
                parts.Add(line[(colon + 1)..].Trim());
            }
        }
        if (Uri.TryCreate(secret.Trim(), UriKind.Absolute, out var uri))
        {
            parts.Add(uri.PathAndQuery);
            parts.Add(Uri.UnescapeDataString(uri.PathAndQuery));
        }
        return parts.Where(p => p.Length >= MinLength && p != "/");
    }
}

/// <summary>The connections one step may use: the owner's, checked for the capability and the features its settings ask for.</summary>
public sealed class StepConnections(
    ConnectionService service,
    ConnectionRegistry registry,
    Guid ownerId,
    IReadOnlyDictionary<Guid, IReadOnlyList<string>> required,
    Action<string> log) : IWorkflowConnections, IDisposable
{
    private readonly List<HttpClient> _clients = [];

    public HashSet<string> Secrets { get; } = [];

    public async Task<TClient> GetAsync<TClient>(ConnectionRef connection, CancellationToken ct)
        where TClient : class
    {
        var capability = registry.CapabilityFor(typeof(TClient))
            ?? throw new InvalidOperationException($"No capability uses the client interface {typeof(TClient).Name}.");
        var resolved = await ResolveAsync(connection, ct);
        var name = resolved.Entity.Name;
        if (!ConnectionRegistry.Provides(resolved.Type.Descriptor, capability.Id, capability.Version))
        {
            throw new NodeException("connection_unavailable", $"The connection “{name}” doesn't provide {capability.Name}.");
        }
        var offered = resolved.Features.GetValueOrDefault(capability.Id) ?? [];
        if (required.GetValueOrDefault(connection.Id)?.FirstOrDefault(f => !offered.Contains(f)) is { } missing)
        {
            var feature = capability.Features.FirstOrDefault(f => f.Id == missing)?.Name ?? missing;
            throw new NodeException("connection_missing_feature", $"The connection “{name}” doesn't offer “{feature}”, which this step needs.");
        }
        Secrets.UnionWith(resolved.Secrets);
        log(resolved.Endpoint is { } endpoint ? $"Using the connection “{name}” ({endpoint.Host})." : $"Using the connection “{name}”.");
        var http = service.Http(resolved);
        _clients.Add(http);
        return (TClient)service.CreateClient(resolved, capability, http);
    }

    public async Task<IReadOnlyList<string>> FeaturesAsync(ConnectionRef connection, string capability, CancellationToken ct) =>
        (await ResolveAsync(connection, ct)).Features.GetValueOrDefault(capability) ?? [];

    private async Task<ResolvedConnection> ResolveAsync(ConnectionRef connection, CancellationToken ct) =>
        await service.FindAsync(ownerId, connection.Id, ct)
            ?? throw new NodeException("connection_unavailable", "The step's connection was deleted, or its kind of connection isn't installed.");

    public void Dispose()
    {
        foreach (var client in _clients)
        {
            client.Dispose();
        }
    }
}
