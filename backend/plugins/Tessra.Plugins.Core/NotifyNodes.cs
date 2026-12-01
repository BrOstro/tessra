using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using Tessra.Plugins.Capabilities;
using Tessra.Plugins.Connections;
using Tessra.Plugins.Workflows;

namespace Tessra.Plugins.Core;

public enum WebhookMethod
{
    Post,
    Put,
    Patch,
    Delete,
    Get,
}

public sealed class SendWebhookNode : NodeDescriptor<SendWebhookNode.Settings>
{
    public sealed record Settings(
        [property: Setting("Connection", Help = "A webhook connection. Its address and headers stay secret."), Required, Connection(HttpEndpoint.CapabilityId)] ConnectionRef Connection,
        [property: Setting("Body", Help = "Sent as JSON. Use values from the trigger and earlier steps."), Bindable] JsonElement Body = default,
        [property: Setting("Method"), Advanced] WebhookMethod Method = WebhookMethod.Post,
        [property: Setting("Path", Help = "Added to the connection's address, such as /files."), Bindable, Advanced, MaxLength(500)] string? Path = null);

    public override string Id => "tessra.core.send-webhook";
    public override int Version => 1;
    public override NodeKind Kind => NodeKind.Action;
    public override NodeCategory Category => NodeCategory.ShareAndNotify;
    public override bool ExternalMutation => true;
    public override DataTransmitted DataTransmitted => DataTransmitted.Metadata;
    public override RetrySafety RetrySafety => RetrySafety.Keyed;
    public override ResourceClass ResourceClass => ResourceClass.External;
    public override TimeSpan Timeout => TimeSpan.FromMinutes(1);
    public override string Name => "Send webhook";
    public override string Description => "Sends JSON to an address you set up as a connection, such as a home automation hub.";
    public override string Icon => "i-lucide-webhook";
    public override IReadOnlyList<NodeOutput> Outputs => [new("status", WorkflowType.Number), new("response", WorkflowType.Any), new("deliveryId", WorkflowType.String)];
}

public sealed class SendWebhookExecutor : INodeExecutor<SendWebhookNode.Settings>
{
    public async Task<NodeResult> ExecuteAsync(NodeContext<SendWebhookNode.Settings> step, CancellationToken ct)
    {
        var s = step.Settings;
        var client = await step.Connections.GetAsync<IHttpEndpointClient>(s.Connection, ct);
        var method = s.Method switch
        {
            WebhookMethod.Put => HttpMethod.Put,
            WebhookMethod.Patch => HttpMethod.Patch,
            WebhookMethod.Delete => HttpMethod.Delete,
            WebhookMethod.Get => HttpMethod.Get,
            _ => HttpMethod.Post,
        };
        if (method != HttpMethod.Get)
        {
            var features = await step.Connections.FeaturesAsync(s.Connection, HttpEndpoint.CapabilityId, ct);
            await step.BeginExternalAsync(ct, keyed: features.Contains(HttpEndpoint.Deduplicates));
        }
        var body = s.Body.ValueKind is JsonValueKind.Undefined || method == HttpMethod.Get ? null : Body(s.Body);
        var response = await client.SendAsync(new EndpointRequest(method, s.Path, body, step.IdempotencyKey, step.Attempt), ct);
        return NodeResult.Next(new JsonObject
        {
            ["status"] = response.Status,
            ["response"] = response.Body?.DeepClone(),
            ["deliveryId"] = step.IdempotencyKey,
        });
    }

    /// <summary>Text that is a JSON object or array, such as a rendered template, is sent as that JSON.</summary>
    private static JsonNode? Body(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String && value.GetString()!.TrimStart() is ['{' or '[', ..] text)
        {
            try
            {
                return JsonNode.Parse(text);
            }
            catch (JsonException)
            {
            }
        }
        return JsonNode.Parse(value.GetRawText());
    }
}

public sealed class NotifyNode : NodeDescriptor<NotifyNode.Settings>
{
    public sealed record Settings(
        [property: Setting("Connection", Help = "Where the message goes, such as a Discord channel."), Required, Connection(Notify.CapabilityId)] ConnectionRef Connection,
        [property: Setting("Message", Help = "Text or a template, such as “Uploaded {{subject.name}}”."), Bindable, Required, Multiline, MaxLength(2000)] TextInput Text,
        [property: Setting("Title"), Bindable, Advanced, MaxLength(256)] string? Title = null,
        [property: Setting("Link", Help = "An http or https address the title links to, such as a share link."), Bindable, Advanced, MaxLength(2000)] string? Link = null);

    public override string Id => "tessra.core.notify";
    public override int Version => 1;
    public override NodeKind Kind => NodeKind.Action;
    public override NodeCategory Category => NodeCategory.ShareAndNotify;
    public override bool ExternalMutation => true;
    public override DataTransmitted DataTransmitted => DataTransmitted.Text;
    public override RetrySafety RetrySafety => RetrySafety.Unsafe;
    public override ResourceClass ResourceClass => ResourceClass.External;
    public override TimeSpan Timeout => TimeSpan.FromMinutes(1);
    public override string Name => "Send notification";
    public override string Description => "Posts a short message through a connection, such as a Discord webhook.";
    public override string Icon => "i-lucide-bell";
    public override IReadOnlyList<NodeOutput> Outputs => [new("messageId", WorkflowType.String)];
}

public sealed class NotifyExecutor : INodeExecutor<NotifyNode.Settings>
{
    public const int MaxText = 2000;

    public async Task<NodeResult> ExecuteAsync(NodeContext<NotifyNode.Settings> step, CancellationToken ct)
    {
        var s = step.Settings;
        var text = (await step.Content.ReadTextAsync(s.Text, MaxText, ct)).Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new NodeException("input_null", "The message is empty.");
        }
        var link = string.IsNullOrWhiteSpace(s.Link) ? null : s.Link.Trim();
        if (link is not null && (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")))
        {
            throw new NodeException("input_invalid", "The link must be an http or https address.");
        }
        var client = await step.Connections.GetAsync<INotifyClient>(s.Connection, ct);
        await step.BeginExternalAsync(ct);
        var result = await client.SendAsync(new Notification(text, string.IsNullOrWhiteSpace(s.Title) ? null : s.Title.Trim(), link), ct);
        return NodeResult.Next(new { messageId = result.MessageId });
    }
}
