using System.Text.Json.Nodes;
using Tessra.Plugins.Connections;

namespace Tessra.Plugins.Capabilities;

/// <summary>Posts a short message to a person or channel, such as a Discord webhook.</summary>
public sealed class Notify : Capability<INotifyClient>
{
    public const string CapabilityId = "notify";

    public override string Id => CapabilityId;

    public override int Version => 1;

    public override string Name => "Notifications";
}

public interface INotifyClient
{
    /// <summary>Sends one message. An outside change: call <c>BeginExternalAsync</c> first.</summary>
    Task<NotifyResult> SendAsync(Notification notification, CancellationToken ct);
}

/// <param name="Text">The message, at most 2,000 characters.</param>
/// <param name="Title">An optional heading.</param>
/// <param name="Link">An optional http or https address the heading links to.</param>
public sealed record Notification(string Text, string? Title = null, string? Link = null);

public sealed record NotifyResult(string? MessageId);

/// <summary>Sends requests to an endpoint the user configured, such as a webhook receiver.</summary>
public sealed class HttpEndpoint : Capability<IHttpEndpointClient>
{
    public const string CapabilityId = "http";

    /// <summary>The receiver drops repeated deliveries with the same <c>Tessra-Delivery</c> header, so retrying is safe.</summary>
    public const string Deduplicates = "deduplicates";

    public override string Id => CapabilityId;

    public override int Version => 1;

    public override string Name => "HTTP endpoints";

    public override IReadOnlyList<CapabilityFeature> Features =>
        [new(Deduplicates, "Deduplicates deliveries", "Repeated requests with the same Tessra-Delivery header are ignored, so failed deliveries can be retried.")];
}

public interface IHttpEndpointClient
{
    /// <summary>Sends one request. An outside change for anything but GET: call <c>BeginExternalAsync</c> first.</summary>
    Task<EndpointResponse> SendAsync(EndpointRequest request, CancellationToken ct);
}

/// <param name="Path">Appended to the endpoint's address; may not change its host.</param>
/// <param name="Body">Sent as JSON, at most 256 KiB.</param>
/// <param name="DeliveryId">Sent as <c>Tessra-Delivery</c>; the same on every attempt.</param>
public sealed record EndpointRequest(HttpMethod Method, string? Path, JsonNode? Body, string DeliveryId, int Attempt);

/// <param name="Body">The response as JSON when it is JSON, otherwise its text, at most 16 KiB.</param>
public sealed record EndpointResponse(int Status, JsonNode? Body);
