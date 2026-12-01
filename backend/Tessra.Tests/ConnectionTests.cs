using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tessra.Api.Connections;
using Tessra.Api.Data;
using Tessra.Api.Jobs;
using Tessra.Api.Plugins;
using Tessra.Api.Workflows;
using Tessra.Plugins;
using Tessra.Plugins.Capabilities;
using Tessra.Plugins.Connections;
using Tessra.Plugins.Workflows;

namespace Tessra.Tests;

public sealed class TestConnectionsPlugin : ITessraPlugin
{
    public string Id => "example.connections";

    public void Configure(ITessraPluginBuilder plugin) => plugin.AddNode<DedupedNode, DedupedExecutor>();
}

/// <summary>A step that only accepts connections whose receiver deduplicates.</summary>
public sealed class DedupedNode : NodeDescriptor<DedupedNode.Settings>
{
    public sealed record Settings([property: Required, Connection(HttpEndpoint.CapabilityId, Features = [HttpEndpoint.Deduplicates])] ConnectionRef Connection);

    public override string Id => "example.connections.deduped";
    public override int Version => 1;
    public override NodeKind Kind => NodeKind.Action;
    public override string Name => "Deduped";
}

public sealed class DedupedExecutor : INodeExecutor<DedupedNode.Settings>
{
    public async Task<NodeResult> ExecuteAsync(NodeContext<DedupedNode.Settings> step, CancellationToken ct)
    {
        await step.Connections.GetAsync<IHttpEndpointClient>(step.Settings.Connection, ct);
        return NodeResult.Next();
    }
}

/// <summary>A local HTTP server that records requests and answers with whatever the test sets.</summary>
public sealed class Receiver : IAsyncDisposable
{
    private readonly WebApplication _app;

    public sealed record Request(string Method, string Path, IReadOnlyDictionary<string, string> Headers, string Body);

    public ConcurrentQueue<Request> Requests { get; } = new();

    public Func<HttpContext, Task>? Handle { get; set; }

    public string Url { get; }

    private Receiver(WebApplication app, string url)
    {
        _app = app;
        Url = url;
    }

    public static async Task<Receiver> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var app = builder.Build();
        Receiver? receiver = null;
        app.Run(async ctx =>
        {
            using var reader = new StreamReader(ctx.Request.Body);
            var body = await reader.ReadToEndAsync();
            receiver!.Requests.Enqueue(new Request(ctx.Request.Method, ctx.Request.Path + ctx.Request.QueryString,
                ctx.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase), body));
            if (receiver.Handle is { } handle)
            {
                await handle(ctx);
            }
            else
            {
                await ctx.Response.WriteAsJsonAsync(new { ok = true });
            }
        });
        await app.StartAsync();
        receiver = new Receiver(app, app.Urls.First());
        return receiver;
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();
}

public sealed class ConnectionTests : IAsyncLifetime
{
    private readonly TessraFactory _factory;
    private Receiver _receiver = null!;
    private string? _cookie;

    public ConnectionTests()
    {
        _factory = new TessraFactory
        {
            Settings = new Dictionary<string, string>
            {
                ["Tessra:Jobs:RetryDelay"] = "00:00:00",
                ["Tessra:Outbound:AllowedHosts:0"] = "127.0.0.1",
                ["Tessra:Outbound:AllowedHosts:1"] = "localhost",
            },
            ExtraServices = s => s.AddTessraPlugins(new ConfigurationBuilder().Build(), typeof(TestConnectionsPlugin)),
        };
    }

    public async Task InitializeAsync() => _receiver = await Receiver.StartAsync();

    public async Task DisposeAsync()
    {
        await _receiver.DisposeAsync();
        _factory.Dispose();
    }

    private JobRunner Runner => _factory.Services.GetRequiredService<JobRunner>();

    private async Task<HttpResponseMessage> ApiAsync(HttpMethod method, string path, object? body = null)
    {
        _cookie ??= await _factory.LoginAsync();
        using var client = _factory.AnonymousClient();
        return await client.SendAsync(TessraFactory.SameOrigin(method, path, body is null ? null : JsonContent.Create(body), _cookie));
    }

    private async Task<JsonElement> ApiJsonAsync(HttpMethod method, string path, object? body = null, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var response = await ApiAsync(method, path, body);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{method} {path}: {(int)response.StatusCode} {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<T> WithDb<T>(Func<TessraDbContext, Task<T>> action)
    {
        using var scope = _factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<TessraDbContext>());
    }

    private async Task DrainAsync()
    {
        for (var i = 0; i < 200; i++)
        {
            await Runner.DispatchOutboxAsync(CancellationToken.None);
            if (await Runner.ClaimAsync("test", CancellationToken.None) is not { } job)
            {
                if (await Runner.DispatchOutboxAsync(CancellationToken.None) == 0)
                {
                    return;
                }
                continue;
            }
            await Runner.RunAsync(job, CancellationToken.None);
        }
        Assert.Fail("Jobs kept coming.");
    }

    private async Task<Guid> UploadAsync()
    {
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent("hello"u8.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        content.Add(file, "file", "hello.txt");
        using var client = _factory.TokenClient();
        var response = await client.PostAsync("/api/v1/uploads", content);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await DrainAsync();
        return id;
    }

    private async Task<JsonElement> WebhookAsync(string url, bool deduplicates = false, string? headers = null, object? limits = null) =>
        await ApiJsonAsync(HttpMethod.Post, "/api/v1/connections",
            new { typeId = "tessra.http.webhook", name = "Hook", settings = new { url, headers, deduplicates }, limits }, HttpStatusCode.Created);

    private static string Definition(Guid connection, string type = "tessra.core.send-webhook@1", string extra = "") => $$"""
        { "schemaVersion": 1, "kind": "library", "trigger": { "type": "tessra.core.manual@1" },
          "steps": [{ "id": "hook", "type": "{{type}}", "settings": { "connection": { "id": "{{connection}}" }{{extra}} } }],
          "edges": [{ "from": "trigger", "to": "hook" }] }
        """;

    private async Task<Guid> PublishAsync(string definition)
    {
        var created = await ApiJsonAsync(HttpMethod.Post, "/api/v1/workflows", new { name = "Hooks", definition = JsonNode.Parse(definition) }, HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();
        await ApiJsonAsync(HttpMethod.Post, $"/api/v1/workflows/{id}/publish");
        await ApiJsonAsync(HttpMethod.Post, $"/api/v1/workflows/{id}/enable");
        return id;
    }

    private async Task<(Guid Workflow, Guid Run)> RunWebhookAsync(Guid connection, string extra = ", \"body\": { \"hello\": \"world\" }")
    {
        var workflow = await PublishAsync(Definition(connection, extra: extra));
        var file = await UploadAsync();
        var result = await ApiJsonAsync(HttpMethod.Post, $"/api/v1/workflows/{workflow}/runs", new { fileIds = new[] { file } });
        var run = result.GetProperty("runs")[0].GetProperty("runId").GetGuid();
        await DrainAsync();
        return (workflow, run);
    }

    private async Task<JsonElement> RunAsync(Guid run) => await ApiJsonAsync(HttpMethod.Get, $"/api/v1/workflow-runs/{run}");

    private static JsonElement Step(JsonElement run, string id = "hook") =>
        run.GetProperty("steps").EnumerateArray().Single(s => s.GetProperty("stepId").GetString() == id);

    private static string State(JsonElement run) => run.GetProperty("run").GetProperty("state").GetString()!;

    private void Respond(params int[] statuses)
    {
        var queue = new ConcurrentQueue<int>(statuses);
        _receiver.Handle = async ctx =>
        {
            ctx.Response.StatusCode = queue.TryDequeue(out var status) ? status : 200;
            await ctx.Response.WriteAsJsonAsync(new { status = ctx.Response.StatusCode });
        };
    }

    [Fact]
    public async Task Secrets_are_encrypted_at_rest_and_never_returned()
    {
        var created = await WebhookAsync($"{_receiver.Url}/hook/secret-path-123", headers: "Authorization: Bearer token-abcdef");
        var id = created.GetProperty("id").GetGuid();
        var settings = created.GetProperty("settings");
        Assert.True(settings.GetProperty("url").GetProperty("set").GetBoolean());
        Assert.True(settings.GetProperty("headers").GetProperty("set").GetBoolean());
        Assert.False(settings.GetProperty("deduplicates").GetBoolean());
        Assert.Equal($"{_receiver.Url}/", created.GetProperty("endpoint").GetString());
        Assert.DoesNotContain("secret-path-123", created.GetRawText());
        Assert.DoesNotContain("token-abcdef", (await ApiJsonAsync(HttpMethod.Get, "/api/v1/connections")).GetRawText());

        var stored = await WithDb(db => db.Set<Connection>().AsNoTracking().SingleAsync(c => c.Id == id));
        Assert.DoesNotContain("secret-path-123", stored.Secrets!);
        Assert.DoesNotContain("token-abcdef", stored.Secrets!);
        Assert.DoesNotContain("secret", stored.Settings);

        var kept = await ApiJsonAsync(HttpMethod.Patch, $"/api/v1/connections/{id}", new { settings = new { url = "", deduplicates = true } });
        Assert.True(kept.GetProperty("settings").GetProperty("url").GetProperty("set").GetBoolean());
        Assert.Contains("deduplicates", kept.GetProperty("features").GetProperty("http").EnumerateArray().Select(f => f.GetString()));

        var cleared = await ApiJsonAsync(HttpMethod.Patch, $"/api/v1/connections/{id}", new { settings = new Dictionary<string, object?> { ["headers"] = null } });
        Assert.False(cleared.GetProperty("settings").GetProperty("headers").GetProperty("set").GetBoolean());
        var missing = await ApiJsonAsync(HttpMethod.Patch, $"/api/v1/connections/{id}", new { settings = new Dictionary<string, object?> { ["url"] = null } }, HttpStatusCode.UnprocessableEntity);
        Assert.Equal("connection_settings_invalid", missing.GetProperty("code").GetString());

        await ApiJsonAsync(HttpMethod.Post, "/api/v1/connections",
            new { typeId = "tessra.discord.webhook", name = "Discord", settings = new { webhookUrl = "https://example.com/api/webhooks/1/abc" } }, HttpStatusCode.UnprocessableEntity);
        await ApiJsonAsync(HttpMethod.Post, "/api/v1/connections",
            new { typeId = "tessra.http.webhook", name = "Private", settings = new { url = _receiver.Url }, allowPrivateNetwork = true }, HttpStatusCode.Created);
    }

    [Fact]
    public async Task Testing_a_connection_reports_each_check_and_changes_nothing()
    {
        var id = (await WebhookAsync($"{_receiver.Url}/hook", headers: "X-Key: abcdefgh")).GetProperty("id").GetGuid();
        var tested = await ApiJsonAsync(HttpMethod.Post, $"/api/v1/connections/{id}/test");
        var checks = tested.GetProperty("lastTest").GetProperty("checks").EnumerateArray().ToDictionary(c => c.GetProperty("id").GetString()!, c => c.GetProperty("status").GetString());
        Assert.Equal("passed", checks["reachable"]);
        Assert.Equal("skipped", checks["auth"]);
        Assert.True(tested.GetProperty("lastTest").GetProperty("passed").GetBoolean());
        var request = Assert.Single(_receiver.Requests);
        Assert.Equal("HEAD", request.Method);
        Assert.Equal("abcdefgh", request.Headers["X-Key"]);
        Assert.StartsWith("Tessra/", request.Headers["User-Agent"]);

        Respond(401);
        tested = await ApiJsonAsync(HttpMethod.Post, $"/api/v1/connections/{id}/test");
        Assert.False(tested.GetProperty("lastTest").GetProperty("passed").GetBoolean());
        Assert.Contains(tested.GetProperty("lastTest").GetProperty("checks").EnumerateArray(), c => c.GetProperty("id").GetString() == "auth" && c.GetProperty("status").GetString() == "failed");
        Assert.Equal(2, tested.GetProperty("today").GetProperty("requests").GetInt32());
    }

    [Theory]
    [InlineData("http://10.0.0.5/hook")]
    [InlineData("http://169.254.169.254/latest/meta-data")]
    [InlineData("http://127.0.0.2:9/hook")]
    [InlineData("http://[::1]:9/hook")]
    public async Task Private_and_metadata_addresses_are_refused(string url)
    {
        var id = (await WebhookAsync(url)).GetProperty("id").GetGuid();
        var tested = await ApiJsonAsync(HttpMethod.Post, $"/api/v1/connections/{id}/test");
        var check = Assert.Single(tested.GetProperty("lastTest").GetProperty("checks").EnumerateArray());
        Assert.Equal("failed", check.GetProperty("status").GetString());
        Assert.Contains("private", check.GetProperty("message").GetString());

        var (_, run) = await RunWebhookAsync(id);
        var result = await RunAsync(run);
        Assert.Equal("failed", State(result));
        Assert.Equal("outbound_blocked", Step(result).GetProperty("errorCode").GetString());
    }

    [Fact]
    public void Address_rules_tell_public_from_private()
    {
        Assert.True(AddressRules.IsPublic(IPAddress.Parse("1.1.1.1")));
        Assert.True(AddressRules.IsPublic(IPAddress.Parse("2606:4700:4700::1111")));
        foreach (var address in new[] { "10.1.2.3", "172.16.0.1", "192.168.1.1", "127.0.0.1", "169.254.169.254", "100.64.0.1", "0.0.0.0", "::1", "fe80::1", "fd00::1", "::ffff:10.0.0.1" })
        {
            Assert.False(AddressRules.IsPublic(IPAddress.Parse(address)), address);
        }
        Assert.True(AddressRules.IsMetadata(IPAddress.Parse("169.254.169.254")));
        Assert.False(AddressRules.IsMetadata(IPAddress.Parse("192.168.1.1")));
    }

    [Fact]
    public async Task Redirects_are_checked_limited_and_drop_credentials_across_origins()
    {
        var port = new Uri(_receiver.Url).Port;
        _receiver.Handle = async ctx =>
        {
            switch (ctx.Request.Path.Value)
            {
                case "/hop":
                    ctx.Response.Redirect($"http://localhost:{port}/landed");
                    break;
                case "/private":
                    ctx.Response.Redirect("http://10.0.0.5/landed");
                    break;
                case "/downgrade":
                    ctx.Response.StatusCode = 200;
                    break;
                case "/loop":
                    ctx.Response.Redirect("/loop");
                    break;
                default:
                    await ctx.Response.WriteAsJsonAsync(new { landed = true });
                    break;
            }
        };
        var outbound = _factory.Services.GetRequiredService<OutboundHttp>();
        using var http = outbound.Create();

        using (var request = new HttpRequestMessage(HttpMethod.Get, $"{_receiver.Url}/hop"))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "secret-token");
            request.Headers.TryAddWithoutValidation("X-Key", "abc");
            using var response = await http.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        var landed = _receiver.Requests.Last();
        Assert.Equal("/landed", landed.Path);
        Assert.False(landed.Headers.ContainsKey("Authorization"));
        Assert.False(landed.Headers.ContainsKey("X-Key"));

        var blocked = await Assert.ThrowsAnyAsync<Exception>(() => http.GetAsync($"{_receiver.Url}/private"));
        Assert.Equal("outbound_blocked", Outbound.Failure(blocked, CancellationToken.None)?.Code);
        var looping = await Assert.ThrowsAnyAsync<Exception>(() => http.GetAsync($"{_receiver.Url}/loop"));
        Assert.Equal("outbound_blocked", Outbound.Failure(looping, CancellationToken.None)?.Code);
        Assert.Equal(4, _receiver.Requests.Count(r => r.Path == "/loop"));
        var schemes = await Assert.ThrowsAnyAsync<Exception>(() => http.GetAsync("ftp://example.com/file"));
        Assert.NotNull(schemes);
    }

    [Fact]
    public async Task Large_responses_and_request_bodies_are_refused()
    {
        _receiver.Handle = async ctx => await ctx.Response.Body.WriteAsync(new byte[OutboundHttp.MaxResponseBytes + 10]);
        var outbound = _factory.Services.GetRequiredService<OutboundHttp>();
        using var http = outbound.Create();
        var large = await Assert.ThrowsAnyAsync<Exception>(() => http.GetAsync($"{_receiver.Url}/big"));
        Assert.Equal("response_too_large", Outbound.Failure(large, CancellationToken.None)?.Code);

        var body = new ByteArrayContent(new byte[OutboundHttp.MaxRequestBytes + 1]);
        var tooBig = await Assert.ThrowsAnyAsync<Exception>(() => http.PostAsync($"{_receiver.Url}/upload", body));
        Assert.Equal("response_too_large", Outbound.Failure(tooBig, CancellationToken.None)?.Code);
    }

    [Fact]
    public async Task An_uncertain_failure_after_an_outside_change_stops_for_confirmation()
    {
        Respond(500);
        var id = (await WebhookAsync($"{_receiver.Url}/hook")).GetProperty("id").GetGuid();
        var (_, run) = await RunWebhookAsync(id);

        var result = await RunAsync(run);
        Assert.Equal("needs_attention", State(result));
        Assert.Equal("needs_confirmation", Step(result).GetProperty("state").GetString());
        Assert.Equal("provider_error", Step(result).GetProperty("errorCode").GetString());
        Assert.Single(_receiver.Requests);

        await ApiJsonAsync(HttpMethod.Post, $"/api/v1/workflow-runs/{run}/steps/hook/confirm", new { action = "retry" });
        await DrainAsync();
        result = await RunAsync(run);
        Assert.Equal("succeeded", State(result));
        Assert.Equal(2, _receiver.Requests.Count);
        Assert.Single(_receiver.Requests.Select(r => r.Headers["Tessra-Delivery"]).Distinct());
        Assert.Equal("{\"hello\":\"world\"}", _receiver.Requests.Last().Body);

        var refused = await ApiJsonAsync(HttpMethod.Post, $"/api/v1/workflow-runs/{run}/steps/hook/confirm", new { action = "retry" }, HttpStatusCode.Conflict);
        Assert.Equal("run_finished", refused.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("done", "succeeded")]
    [InlineData("fail", "failed")]
    public async Task Confirming_settles_the_step_without_sending_again(string action, string state)
    {
        Respond(503);
        var id = (await WebhookAsync($"{_receiver.Url}/hook")).GetProperty("id").GetGuid();
        var (_, run) = await RunWebhookAsync(id);
        Assert.Equal("needs_attention", State(await RunAsync(run)));

        await ApiJsonAsync(HttpMethod.Post, $"/api/v1/workflow-runs/{run}/steps/hook/confirm", new { action });
        await DrainAsync();
        var result = await RunAsync(run);
        Assert.Equal(state, State(result));
        Assert.Single(_receiver.Requests);
    }

    [Fact]
    public async Task A_deduplicating_receiver_is_retried_with_the_same_delivery_id_and_every_attempt_counts()
    {
        Respond(500, 502);
        var id = (await WebhookAsync($"{_receiver.Url}/hook", deduplicates: true)).GetProperty("id").GetGuid();
        var (_, run) = await RunWebhookAsync(id);

        var result = await RunAsync(run);
        Assert.Equal("succeeded", State(result));
        Assert.Equal(3, Step(result).GetProperty("attempts").GetInt32());
        Assert.Single(_receiver.Requests.Select(r => r.Headers["Tessra-Delivery"]).Distinct());
        Assert.Equal(3, await WithDb(db => db.Set<ConnectionUsage>().Where(u => u.ConnectionId == id).SumAsync(u => u.Requests)));
    }

    [Theory]
    [InlineData(400, "provider_rejected")]
    [InlineData(401, "connection_auth_failed")]
    public async Task Rejections_fail_without_retrying(int status, string code)
    {
        Respond(status, status, status);
        var id = (await WebhookAsync($"{_receiver.Url}/hook", deduplicates: true)).GetProperty("id").GetGuid();
        var (_, run) = await RunWebhookAsync(id);
        var result = await RunAsync(run);
        Assert.Equal("failed", State(result));
        Assert.Equal(code, Step(result).GetProperty("errorCode").GetString());
        Assert.Single(_receiver.Requests);
    }

    [Fact]
    public async Task Throttling_waits_without_using_an_attempt()
    {
        var calls = 0;
        _receiver.Handle = async ctx =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                ctx.Response.StatusCode = 429;
                ctx.Response.Headers.RetryAfter = "0";
                return;
            }
            await ctx.Response.WriteAsJsonAsync(new { ok = true });
        };
        var id = (await WebhookAsync($"{_receiver.Url}/hook")).GetProperty("id").GetGuid();
        var (_, run) = await RunWebhookAsync(id);
        var result = await RunAsync(run);
        Assert.Equal("succeeded", State(result));
        Assert.Equal(1, Step(result).GetProperty("attempts").GetInt32());
        Assert.Equal(2, _receiver.Requests.Count);
    }

    [Fact]
    public async Task A_daily_limit_makes_the_step_wait()
    {
        var id = (await WebhookAsync($"{_receiver.Url}/hook", limits: new { perDay = 1 })).GetProperty("id").GetGuid();
        var (workflow, first) = await RunWebhookAsync(id);
        Assert.Equal("succeeded", State(await RunAsync(first)));

        var file = await UploadAsync();
        var second = (await ApiJsonAsync(HttpMethod.Post, $"/api/v1/workflows/{workflow}/runs", new { fileIds = new[] { file } })).GetProperty("runs")[0].GetProperty("runId").GetGuid();
        await DrainAsync();
        var result = await RunAsync(second);
        Assert.Equal("waiting", State(result));
        Assert.Equal("connection_limit_reached", Step(result).GetProperty("errorCode").GetString());
        Assert.Single(_receiver.Requests);
    }

    [Fact]
    public async Task Secrets_are_redacted_from_errors()
    {
        _receiver.Handle = async ctx =>
        {
            ctx.Response.StatusCode = 400;
            await ctx.Response.WriteAsync($"Unknown hook {ctx.Request.Path} with key {ctx.Request.Headers["X-Key"]}");
        };
        var id = (await WebhookAsync($"{_receiver.Url}/hook/very-secret-path", headers: "X-Key: key-0123456789")).GetProperty("id").GetGuid();
        var (_, run) = await RunWebhookAsync(id);
        var result = (await RunAsync(run)).GetRawText();
        Assert.Contains("provider_rejected", result);
        Assert.DoesNotContain("very-secret-path", result);
        Assert.DoesNotContain("key-0123456789", result);
        Assert.Contains(Redactor.Mask, result);
    }

    [Fact]
    public async Task A_connection_used_by_a_published_workflow_cant_be_deleted()
    {
        var id = (await WebhookAsync($"{_receiver.Url}/hook")).GetProperty("id").GetGuid();
        var workflow = await PublishAsync(Definition(id, extra: ", \"body\": { \"a\": 1 }"));
        var listed = await ApiJsonAsync(HttpMethod.Get, $"/api/v1/connections/{id}");
        Assert.Equal(workflow, Assert.Single(listed.GetProperty("usedBy").EnumerateArray()).GetProperty("workflowId").GetGuid());

        var refused = await ApiJsonAsync(HttpMethod.Delete, $"/api/v1/connections/{id}", expected: HttpStatusCode.Conflict);
        Assert.Equal("connection_in_use", refused.GetProperty("code").GetString());

        await ApiJsonAsync(HttpMethod.Delete, $"/api/v1/workflows/{workflow}", expected: HttpStatusCode.NoContent);
        await ApiJsonAsync(HttpMethod.Delete, $"/api/v1/connections/{id}", expected: HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Validation_checks_the_connections_capability_and_features()
    {
        var plain = (await WebhookAsync($"{_receiver.Url}/hook")).GetProperty("id").GetGuid();
        var deduped = (await WebhookAsync($"{_receiver.Url}/hook", deduplicates: true)).GetProperty("id").GetGuid();
        var discord = (await ApiJsonAsync(HttpMethod.Post, "/api/v1/connections",
            new { typeId = "tessra.discord.webhook", name = "Discord", settings = new { webhookUrl = "https://discord.com/api/webhooks/123/abc-DEF_1" } }, HttpStatusCode.Created)).GetProperty("id").GetGuid();

        async Task<List<string>> CodesAsync(string definition)
        {
            var created = await ApiJsonAsync(HttpMethod.Post, "/api/v1/workflows", new { name = "Draft", definition = JsonNode.Parse(definition) }, HttpStatusCode.Created);
            var result = await ApiJsonAsync(HttpMethod.Post, $"/api/v1/workflows/{created.GetProperty("id").GetGuid()}/validate");
            return [.. result.GetProperty("issues").EnumerateArray().Select(i => i.GetProperty("code").GetString()!)];
        }

        Assert.Contains("connection_missing_feature", await CodesAsync(Definition(plain, "example.connections.deduped@1")));
        Assert.DoesNotContain("connection_missing_feature", await CodesAsync(Definition(deduped, "example.connections.deduped@1")));
        Assert.Contains("connection_wrong_capability", await CodesAsync(Definition(discord)));
        Assert.Contains("connection_unavailable", await CodesAsync(Definition(Guid.NewGuid())));
        Assert.Contains("setting_not_bindable", await CodesAsync(Definition(plain).Replace($"{{ \"id\": \"{plain}\" }}", "{ \"ref\": \"trigger.file\" }")));
    }

    [Fact]
    public async Task Tests_use_placeholders_unless_outside_changes_are_allowed()
    {
        var id = (await WebhookAsync($"{_receiver.Url}/hook")).GetProperty("id").GetGuid();
        var created = await ApiJsonAsync(HttpMethod.Post, "/api/v1/workflows",
            new { name = "Draft", definition = JsonNode.Parse(Definition(id, extra: ", \"body\": { \"a\": 1 }")) }, HttpStatusCode.Created);
        var workflow = created.GetProperty("id").GetGuid();
        var file = await UploadAsync();

        var run = (await ApiJsonAsync(HttpMethod.Post, $"/api/v1/workflows/{workflow}/test", new { fileId = file })).GetProperty("runId").GetGuid();
        await DrainAsync();
        var result = await RunAsync(run);
        Assert.Equal("succeeded", State(result));
        Assert.Empty(_receiver.Requests);
        var history = result.GetProperty("history").EnumerateArray().Last(h => h.GetProperty("stepId").GetString() == "hook");
        Assert.Equal(0, history.GetProperty("outputs").GetProperty("status").GetInt32());
        Assert.Equal(JsonValueKind.String, history.GetProperty("outputs").GetProperty("deliveryId").ValueKind);
        Assert.Contains("placeholders", history.GetProperty("log").GetString());

        run = (await ApiJsonAsync(HttpMethod.Post, $"/api/v1/workflows/{workflow}/test", new { fileId = file, externalMutations = true })).GetProperty("runId").GetGuid();
        await DrainAsync();
        result = await RunAsync(run);
        Assert.Equal("succeeded", State(result));
        Assert.True(result.GetProperty("run").GetProperty("testExternalMutations").GetBoolean());
        Assert.Single(_receiver.Requests);
    }

    [Fact]
    public void Capability_and_connection_type_conflicts_fail_at_startup()
    {
        var notify = new CapabilityRegistration(null, new Notify());
        Assert.Throws<InvalidOperationException>(() => new ConnectionRegistry([notify, new CapabilityRegistration("x.y", new Notify())], []));
        var webhook = new ConnectionTypeRegistration("tessra.http", "1", new Tessra.Plugins.Http.WebhookConnection(), typeof(Tessra.Plugins.Http.WebhookConnectionType));
        var unknown = Assert.Throws<InvalidOperationException>(() => new ConnectionRegistry([notify], [webhook]));
        Assert.Contains("isn't registered", unknown.Message);
        Assert.Throws<InvalidOperationException>(() => new ConnectionRegistry([notify, new CapabilityRegistration(null, new HttpEndpoint())], [webhook, webhook]));
        using var clashing = new TessraFactory { ExtraServices = s => s.AddTessraPlugins(new ConfigurationBuilder().Build(), typeof(ClashingPlugin)) };
        var startup = Assert.ThrowsAny<Exception>(() => clashing.Services);
        Assert.Contains("same client interface", startup.ToString());
    }
}

public sealed class ClashingPlugin : ITessraPlugin
{
    public string Id => "example.clash";

    public void Configure(ITessraPluginBuilder plugin) => plugin.AddCapability<ClashingCapability>();
}

public sealed class ClashingCapability : Capability<INotifyClient>
{
    public override string Id => "example.clash.notify";
    public override int Version => 1;
    public override string Name => "Clash";
}
