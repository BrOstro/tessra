using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Tessra.Plugins.Capabilities;
using Tessra.Plugins.Connections;
using Tessra.Plugins.Workflows;

namespace Tessra.Plugins.Discord;

public sealed class DiscordPlugin : ITessraPlugin
{
    public string Id => "tessra.discord";

    public void Configure(ITessraPluginBuilder plugin) => plugin.AddConnectionType<DiscordWebhookConnection, DiscordWebhookConnectionType>();
}

public sealed class DiscordWebhookConnection : ConnectionTypeDescriptor<DiscordWebhookConnection.Settings>
{
    public const string UrlPattern = @"^https://((ptb|canary)\.)?(discord|discordapp)\.com/api/(v\d+/)?webhooks/\d+/[A-Za-z0-9_-]+/?$";

    public sealed record Settings(
        [property: Setting("Webhook URL", Help = "In Discord: channel settings › Integrations › Webhooks › Copy Webhook URL. Kept secret."), Required, Secret, MaxLength(500), RegularExpression(UrlPattern)] string WebhookUrl,
        [property: Setting("Post as", Help = "The name messages show. Leave empty to use the webhook's own."), MaxLength(80)] string? Username = null);

    public override string Id => "tessra.discord.webhook";
    public override string Name => "Discord webhook";
    public override string Description => "Posts messages to a Discord channel.";
    public override string Icon => "i-lucide-message-square";
    public override IReadOnlyList<ProvidedCapability> Provides => [new(Notify.CapabilityId, 1)];

    protected override Uri? EndpointOf(Settings settings) => new(new Uri(settings.WebhookUrl).GetLeftPart(UriPartial.Authority));
}

public sealed class DiscordWebhookConnectionType : IConnectionType<DiscordWebhookConnection.Settings>
{
    public const int MaxContent = 2000;

    public object CreateClient(ConnectionContext<DiscordWebhookConnection.Settings> connection, Capability capability) => new Client(connection);

    /// <summary>Reading a webhook doesn't post anything, and shows whether Discord still knows it.</summary>
    public async Task<ConnectionTestResult> TestAsync(ConnectionContext<DiscordWebhookConnection.Settings> connection, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, connection.Settings.WebhookUrl);
        using var response = await connection.Http.SendAsync(request, ct);
        var reachable = new ConnectionCheck(ConnectionChecks.Reachable, "Reachable", CheckStatus.Passed);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
        {
            return new ConnectionTestResult([reachable, new ConnectionCheck(ConnectionChecks.Auth, "Webhook", CheckStatus.Failed, "Discord doesn't know this webhook. It may have been deleted.")]);
        }
        if (!response.IsSuccessStatusCode)
        {
            return new ConnectionTestResult([new ConnectionCheck(ConnectionChecks.Reachable, "Reachable", CheckStatus.Failed, $"Discord answered with {(int)response.StatusCode}.")]);
        }
        var body = await Outbound.ReadBodyAsync(response, 16 * 1024, ct);
        var channel = body?["name"]?.GetValue<string>();
        return new ConnectionTestResult([reachable, new ConnectionCheck(ConnectionChecks.Auth, "Webhook", CheckStatus.Passed, channel is null ? null : $"Posts as “{channel}”.")]);
    }

    private sealed class Client(ConnectionContext<DiscordWebhookConnection.Settings> connection) : INotifyClient
    {
        public async Task<NotifyResult> SendAsync(Notification notification, CancellationToken ct)
        {
            var payload = new JsonObject { ["allowed_mentions"] = new JsonObject { ["parse"] = new JsonArray() } };
            if (!string.IsNullOrWhiteSpace(connection.Settings.Username))
            {
                payload["username"] = connection.Settings.Username;
            }
            if (notification.Title is { } title)
            {
                var embed = new JsonObject { ["title"] = Cut(title, 256), ["description"] = Cut(notification.Text, 4096) };
                if (notification.Link is { } link)
                {
                    embed["url"] = link;
                }
                payload["embeds"] = new JsonArray(embed);
            }
            else
            {
                payload["content"] = Cut(notification.Link is { } link ? $"{notification.Text}\n{link}" : notification.Text, MaxContent);
            }
            var url = connection.Settings.WebhookUrl.TrimEnd('/') + "?wait=true";
            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"),
            };
            using var response = await Outbound.SendAsync(connection.Http, request, ct);
            var body = await Outbound.ReadBodyAsync(response, 16 * 1024, ct);
            return new NotifyResult(body is JsonObject o && o["id"] is JsonValue id && id.TryGetValue<string>(out var messageId) ? messageId : null);
        }

        private static string Cut(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
    }
}
