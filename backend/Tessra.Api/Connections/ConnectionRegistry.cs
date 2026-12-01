using Microsoft.Extensions.DependencyInjection.Extensions;
using Tessra.Api.Workflows;
using Tessra.Plugins.Capabilities;
using Tessra.Plugins.Connections;
using Tessra.Plugins.Workflows;

namespace Tessra.Api.Connections;

/// <param name="PluginId">The plugin that registered it, or null for a core capability.</param>
public sealed record CapabilityRegistration(string? PluginId, Capability Capability);

public sealed record ConnectionTypeRegistration(string PluginId, string PluginRelease, ConnectionTypeDescriptor Descriptor, Type ImplementationType);

public static class ConnectionServiceCollectionExtensions
{
    public static IServiceCollection AddCapability(this IServiceCollection services, CapabilityRegistration registration) =>
        services.AddSingleton(registration);

    public static IServiceCollection AddConnectionType(this IServiceCollection services, ConnectionTypeRegistration registration)
    {
        var descriptor = registration.Descriptor;
        var expected = typeof(IConnectionType<>).MakeGenericType(descriptor.SettingsType);
        if (!expected.IsAssignableFrom(registration.ImplementationType))
        {
            throw new InvalidOperationException($"{registration.ImplementationType.Name} for connection type '{descriptor.Id}' must implement IConnectionType<{descriptor.SettingsType.Name}>.");
        }
        if (descriptor.Timeout <= TimeSpan.Zero || descriptor.Timeout > TimeSpan.FromMinutes(5))
        {
            throw new InvalidOperationException($"Connection type '{descriptor.Id}' may declare a timeout of at most 5 minutes.");
        }
        services.TryAddScoped(registration.ImplementationType);
        services.AddSingleton(registration);
        return services;
    }

    public static IServiceCollection AddTessraConnections(this IServiceCollection services)
    {
        services.AddCapability(new CapabilityRegistration(null, new Notify()));
        services.AddCapability(new CapabilityRegistration(null, new HttpEndpoint()));
        services.AddSingleton<ConnectionRegistry>();
        services.AddSingleton<OutboundHttp>();
        services.AddSingleton<ConnectionLimiter>();
        services.AddScoped<ConnectionService>();
        return services;
    }
}

/// <summary>Every registered capability, by id and version, and every connection type with its settings schema.</summary>
public sealed class ConnectionRegistry
{
    private readonly Dictionary<string, CapabilityRegistration> _capabilities = [];
    private readonly Dictionary<Type, Capability> _byClient = [];
    private readonly Dictionary<string, ConnectionTypeRegistration> _types = [];
    private readonly Dictionary<string, IReadOnlyList<SettingSpec>> _settings = [];

    public ConnectionRegistry(IEnumerable<CapabilityRegistration> capabilities, IEnumerable<ConnectionTypeRegistration> types)
    {
        foreach (var c in capabilities)
        {
            var capability = c.Capability;
            if (!_capabilities.TryAdd(capability.Key, c))
            {
                throw new InvalidOperationException($"Two capabilities are registered as '{capability.Key}'.");
            }
            if (!_byClient.TryAdd(capability.ClientType, capability))
            {
                throw new InvalidOperationException($"Capabilities '{_byClient[capability.ClientType].Key}' and '{capability.Key}' use the same client interface {capability.ClientType.Name}.");
            }
            if (capability.Features.GroupBy(f => f.Id).FirstOrDefault(g => g.Count() > 1) is { } feature)
            {
                throw new InvalidOperationException($"Capability '{capability.Key}' declares feature '{feature.Key}' twice.");
            }
        }
        foreach (var t in types)
        {
            var d = t.Descriptor;
            if (!_types.TryAdd(d.Id, t))
            {
                throw new InvalidOperationException($"Two connection types are registered as '{d.Id}'.");
            }
            if (d.Provides.Count == 0)
            {
                throw new InvalidOperationException($"Connection type '{d.Id}' provides no capability.");
            }
            foreach (var provided in d.Provides)
            {
                if (Capability(provided.Id, provided.Version) is not { } capability)
                {
                    throw new InvalidOperationException($"Connection type '{d.Id}' provides '{provided.Id}@{provided.Version}', which isn't registered.");
                }
                if (provided.Features?.FirstOrDefault(f => capability.Features.All(x => x.Id != f)) is { } unknown)
                {
                    throw new InvalidOperationException($"Connection type '{d.Id}' offers feature '{unknown}', which '{capability.Key}' doesn't declare.");
                }
            }
            var specs = SettingsSchema.For(d.SettingsType);
            if (specs.FirstOrDefault(s => s.Type is WorkflowType.Connection or WorkflowType.Content or WorkflowType.Attachment or WorkflowType.WorkingAttachment) is { } bad)
            {
                throw new InvalidOperationException($"Setting '{bad.Name}' of connection type '{d.Id}' has a type connections can't use.");
            }
            _settings[d.Id] = specs;
        }
    }

    public IEnumerable<CapabilityRegistration> Capabilities => _capabilities.Values.OrderBy(c => c.Capability.Key, StringComparer.Ordinal);

    public IEnumerable<ConnectionTypeRegistration> Types => _types.Values.OrderBy(t => t.Descriptor.Name, StringComparer.Ordinal);

    public Capability? Capability(string id, int version) => _capabilities.GetValueOrDefault($"{id}@{version}")?.Capability;

    public Capability? CapabilityFor(Type client) => _byClient.GetValueOrDefault(client);

    public ConnectionTypeRegistration? Type(string id) => _types.GetValueOrDefault(id);

    public IReadOnlyList<SettingSpec> Settings(ConnectionTypeRegistration type) => _settings[type.Descriptor.Id];

    public static bool Provides(ConnectionTypeDescriptor type, string capability, int version) =>
        type.Provides.Any(p => p.Id == capability && p.Version == version);
}
