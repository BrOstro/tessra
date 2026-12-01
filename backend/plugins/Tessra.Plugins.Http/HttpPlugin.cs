using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text;
using Tessra.Plugins.Capabilities;
using Tessra.Plugins.Connections;
using Tessra.Plugins.Workflows;

namespace Tessra.Plugins.Http;

public sealed class HttpPlugin : ITessraPlugin
{
    public string Id => "tessra.http";

    public void Configure(ITessraPluginBuilder plugin) => plugin.AddConnectionType<WebhookConnection, WebhookConnectionType>();
}

public sealed class WebhookConnection : ConnectionTypeDescriptor<WebhookConnection.Settings>
{
    public const string HeaderPattern = @"^\s*([!#$%&'*+.^_`|~0-9A-Za-z-]+[ \t]*:[^\r\n]*(\r?\n\s*[!#$%&'*+.^_`|~0-9A-Za-z-]+[ \t]*:[^\r\n]*)*)?\s*$";

    public sealed record Settings(
        [property: Setting("Address", Help = "The full address deliveries go to, such as https://hooks.example.com/tessra. Kept secret."), Required, Secret, MaxLength(2000), RegularExpression(@"^https?://\S+$")] string Url,
        [property: Setting("Headers", Help = "One per line, such as Authorization: Bearer abc123. Kept secret."), Secret, Multiline, MaxLength(4000), RegularExpression(HeaderPattern)] string? Headers = null,
        [property: Setting("The receiver ignores repeated deliveries", Help = "Turn on only if the receiver drops requests whose Tessra-Delivery header it has already seen. Failed deliveries are then retried instead of waiting for you.")] bool Deduplicates = false);

    public override string Id => "tessra.http.webhook";
    public override string Name => "Webhook";
    public override string Description => "Sends JSON to an address you choose, with optional secret headers.";
    public override string Icon => "i-lucide-webhook";
    public override IReadOnlyList<ProvidedCapability> Provides => [new(HttpEndpoint.CapabilityId, 1, [HttpEndpoint.Deduplicates])];

    protected override Uri? EndpointOf(Settings settings) => new(new Uri(settings.Url).GetLeftPart(UriPartial.Authority));

    protected override IReadOnlyDictionary<string, IReadOnlyList<string>> FeaturesOf(Settings settings) =>
        new Dictionary<string, IReadOnlyList<string>> { [HttpEndpoint.CapabilityId] = settings.Deduplicates ? [HttpEndpoint.Deduplicates] : [] };
}

public sealed class WebhookConnectionType : IConnectionType<WebhookConnection.Settings>
{
    public const int MaxResponseBytes = 16 * 1024;
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase) { "Host", "Content-Length", "Content-Type", "Transfer-Encoding", "Connection", "User-Agent" };

    public object CreateClient(ConnectionContext<WebhookConnection.Settings> connection, Capability capability) => new Client(connection);

    public async Task<ConnectionTestResult> TestAsync(ConnectionContext<WebhookConnection.Settings> connection, CancellationToken ct)
    {
        using var request = Request(connection.Settings, HttpMethod.Head, new Uri(connection.Settings.Url));
        using var response = await connection.Http.SendAsync(request, ct);
        var status = (int)response.StatusCode;
        var auth = response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
            ? new ConnectionCheck(ConnectionChecks.Auth, "Credentials", CheckStatus.Failed, $"The receiver refused the headers ({status}).")
            : new ConnectionCheck(ConnectionChecks.Auth, "Credentials", CheckStatus.Skipped, "Only a delivery can show whether the receiver accepts the headers.");
        return new ConnectionTestResult([
            new ConnectionCheck(ConnectionChecks.Reachable, "Reachable", CheckStatus.Passed, $"The receiver answered ({status})."),
            auth,
            new ConnectionCheck(ConnectionChecks.Feature(HttpEndpoint.Deduplicates), "Deduplicates deliveries", CheckStatus.Skipped,
                connection.Settings.Deduplicates ? "Tessra can't check this. It relies on your setting." : null),
        ]);
    }

    internal static HttpRequestMessage Request(WebhookConnection.Settings settings, HttpMethod method, Uri target)
    {
        var request = new HttpRequestMessage(method, target);
        foreach (var line in (settings.Headers ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }
            var name = line[..colon].Trim();
            if (!Reserved.Contains(name) && !name.StartsWith("Tessra-", StringComparison.OrdinalIgnoreCase))
            {
                request.Headers.TryAddWithoutValidation(name, line[(colon + 1)..].Trim());
            }
        }
        return request;
    }

    private sealed class Client(ConnectionContext<WebhookConnection.Settings> connection) : IHttpEndpointClient
    {
        public async Task<EndpointResponse> SendAsync(EndpointRequest request, CancellationToken ct)
        {
            var target = Target(new Uri(connection.Settings.Url), request.Path);
            using var message = Request(connection.Settings, request.Method, target);
            message.Headers.TryAddWithoutValidation("Tessra-Delivery", request.DeliveryId);
            message.Headers.TryAddWithoutValidation("Tessra-Attempt", request.Attempt.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (request.Body is not null)
            {
                message.Content = new StringContent(request.Body.ToJsonString(), Encoding.UTF8, "application/json");
            }
            using var response = await Outbound.SendAsync(connection.Http, message, ct);
            return new EndpointResponse((int)response.StatusCode, await Outbound.ReadBodyAsync(response, MaxResponseBytes, ct));
        }

        private static Uri Target(Uri address, string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return address;
            }
            var builder = new UriBuilder(address);
            var extra = path.Trim();
            var query = "";
            if (extra.IndexOf('?') is var q and >= 0)
            {
                query = extra[(q + 1)..];
                extra = extra[..q];
            }
            builder.Path = builder.Path.TrimEnd('/') + "/" + extra.TrimStart('/');
            if (query.Length > 0)
            {
                builder.Query = builder.Query.Length > 1 ? builder.Query[1..] + "&" + query : query;
            }
            var target = builder.Uri;
            if (Uri.Compare(target, address, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) != 0)
            {
                throw new NodeException("input_invalid", "The path can't change the connection's address.");
            }
            return target;
        }
    }
}
