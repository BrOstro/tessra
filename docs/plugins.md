# Writing a plugin

A plugin adds background work to Tessra: jobs that react to events, jobs on a schedule, and file processors that make previews or read details from uploaded files. Image thumbnails are themselves a plugin (`backend/plugins/Tessra.Plugins.Images`), and they use the same contracts described here.

Plugins are compiled into the server. They run with the server's full trust, so only add a plugin whose source you have reviewed. Tessra does not download or load plugins at runtime. External workers in other languages are planned separately (PROJECT.md §11).

## Project layout

1. Create a class library under `backend/plugins/`, for example `backend/plugins/Tessra.Plugins.Example/`, targeting the same .NET version as the server.
2. Reference only the contracts: `<ProjectReference Include="../../Tessra.Plugins/Tessra.Plugins.csproj" />`. Pin every package to an exact version.
3. Add a reference to your project in `backend/Tessra.Api/Tessra.Api.csproj`, add it to `Tessra.slnx`, and add its `.csproj` to the restore step in the `Dockerfile`.

Tessra finds every `ITessraPlugin` in the libraries that depend on `Tessra.Plugins`, so no registration code in the server is needed.

## The plugin class

```csharp
public sealed class ExamplePlugin : ITessraPlugin
{
    public string Id => "example.hello";

    public void Configure(ITessraPluginBuilder plugin)
    {
        plugin.AddJob<GreetJob>("example.hello.greet", maxAttempts: 3);
        plugin.OnEvent(TessraEvents.FileUploaded, "example.hello.greet");
        plugin.AddFileProcessor<ExampleProcessor>();
    }
}
```

- **Id** is lowercase, dot-separated and globally unique. Every job and processor id must start with it.
- **Configuration** for the plugin lives under `Tessra:Plugins:{Id}` (in Docker, `Tessra__Plugins__example.hello__Setting`). `plugin.Configuration` is that section.
- `Tessra:Plugins:{Id}:Enabled=false` turns a plugin off without rebuilding.
- `plugin.Services` is the server's service collection, for anything your handlers need.

## Jobs

A job handler implements `IJobHandler`. Handlers are resolved per run from a fresh dependency injection scope.

```csharp
public sealed class GreetJob(ILogger<GreetJob> logger) : IJobHandler
{
    public Task RunAsync(JobContext job, CancellationToken ct)
    {
        logger.LogInformation("Uploaded: {Payload}", job.Payload);
        return Task.CompletedTask;
    }
}
```

- **At least once.** A job can run again after a crash, a timeout or a lost lease. Write handlers so a second run does no harm.
- **Failures.** Any exception is retried with a growing delay until the job runs out of attempts, then it shows under Settings > Operations. Throw `PermanentJobException` when retrying can't help, such as invalid input.
- **Cancellation.** Honor the `CancellationToken`. It fires on timeout (default 10 minutes) and on shutdown. A job stopped by shutdown is requeued without using an attempt.
- **Events.** `OnEvent` queues the job with the event's JSON payload, which includes `fileId` or `folderId` and `ownerId`. See `TessraEvents` for the event names.
- **Schedules.** `AddRecurringJob(name, interval)` runs a job every interval, at most once a minute.

## File processors

A file processor turns one file into derivatives (such as a thumbnail) and facts (size, date taken). Tessra does the rest: it queues the processor after each upload, retries it, reads the original into a seekable stream, checks and stores the output, applies the file's access rules and lifecycle to derivatives, replaces older output, and processes existing files when the processor is new or its `Version` changes.

```csharp
public sealed class ExampleProcessor : IFileProcessor
{
    public string Id => "example.hello.preview";
    public int Version => 1;

    public bool Accepts(ProcessorFile file) => file.MimeType == "image/png";

    public Task<ProcessorResult> ProcessAsync(ProcessorFile file, Stream content, CancellationToken ct)
    {
        var result = new ProcessorResult { Facts = new FileFacts(Width: 640, Height: 480) };
        result.Derivatives.Add(new DerivativeOutput(DerivativeKinds.Thumbnail, "image/webp", bytes, 320, 240));
        return Task.FromResult(result);
    }
}
```

- `MimeType` is detected by Tessra from the bytes, never taken from the client.
- Derivatives are limited to `image/webp`, `image/png` and `image/jpeg`, 10 MiB each, one per kind. The `thumbnail` kind is what the library, the inspector, ShareX and share-link previews show. A thumbnail must not carry metadata from the original.
- A processor must never change the original, and must protect itself against hostile input: check pixel counts before decoding, and set limits on anything that can grow.
- Raise `Version` whenever the output changes; files made by an older version are processed again in the background.
- A failed processor never affects the file. The inspector shows that the preview couldn't be made and offers a retry.
- To read facts from content that isn't saved yet (an upload going through an intake workflow, a working file), also register an `IContentInspector` as a singleton on `plugin.Services`. It gets a seekable stream and must not dispose it.

## Workflow nodes

A workflow node is two classes: a **descriptor** (data the editor and validation read) and an **executor** (the code that runs a step). The built-in nodes are a plugin like any other, in `backend/plugins/Tessra.Plugins.Core`; read them for complete examples. The full contract is in [workflows.md](workflows.md#nodes).

```csharp
public void Configure(ITessraPluginBuilder plugin) => plugin.AddNode<UpperNode, UpperExecutor>();

public sealed class UpperNode : NodeDescriptor<UpperNode.Settings>
{
    public sealed record Settings(
        [property: Setting("Text"), Bindable, Required, MaxLength(1000)] string Text);

    public override string Id => "example.hello.upper";
    public override int Version => 1;
    public override NodeKind Kind => NodeKind.Transform;
    public override NodeCategory Category => NodeCategory.AiAndText;
    public override string Name => "Uppercase";
    public override IReadOnlyList<NodeOutput> Outputs => [new("text", WorkflowType.String)];
}

public sealed class UpperExecutor : INodeExecutor<UpperNode.Settings>
{
    public Task<NodeResult> ExecuteAsync(NodeContext<UpperNode.Settings> step, CancellationToken ct) =>
        Task.FromResult(NodeResult.Next(new { text = step.Settings.Text.ToUpperInvariant() }));
}
```

- **The settings record is the form.** Tessra derives the settings schema from it: `Required`, `MaxLength`, `Range` and `RegularExpression` from `System.ComponentModel.DataAnnotations`, and `Setting` (label, help), `Bindable`, `Advanced` and `Multiline` from the contracts. Nullable types may be `null`; constructor defaults are the defaults. Use `FileRef`, `FolderRef` and `TagRef` for library resources, `ContentRef` for a working file, and `JsonElement` for a value of any type (it tells a missing value, `Undefined`, from `null`).
- **Raise `Version`** when settings, outputs or ports change in a way saved workflows can't use. Old revisions keep the version they pinned.
- **Change files only through `step.Files`.** Each call is fenced by the step's lease and the run's cancellation, locks the file, and is recorded so a retry gets the first result instead of acting twice. Reaching the database directly is a review failure.
- **Fail with `NodeException(code, message, retryable)`.** Other exceptions are retried unless the node declares `RetrySafety.Unsafe`.
- **Content nodes** (`NodeKind.Content`) take a `ContentRef` setting (bindable) and return a new one. Read with `step.Content.OpenReadAsync` and write with `step.Content.CreateAsync(name, write)`; never change the input, and return the input's reference when there is nothing to do. Tessra detects the new file's type and enforces the run's working limits. `backend/plugins/Tessra.Plugins.Images/ImageNodes.cs` has examples.
- Return `NodeResult.Next(outputs)`, `NodeResult.ToPort(port, outputs)` for nodes with several ports (override `PortsFor`), `NodeResult.Wait(until)` or `NodeResult.Stop(reason)`. Outputs must be declared and are at most 64 KiB.

## Connections

A connection is an outside service a user sets up once (a webhook, a Discord channel, an AI provider). Nodes never take a URL or a key; they take a connection and ask it for a **capability**, an interface such as `INotifyClient`. Connection types implement capabilities, so a new notification service is one connection type and every notify node can use it. The design is in [workflows.md](workflows.md#connections); `backend/plugins/Tessra.Plugins.Discord` and `Tessra.Plugins.Http` are complete examples. The contract is experimental (version 1) until 1.0.

### Capabilities

A capability is an id, a major version and a client interface, with optional **features** a connection may or may not have. Core defines `notify@1` and `http@1` (feature `deduplicates`) in `Tessra.Plugins.Capabilities`. A plugin can add its own with `plugin.AddCapability<MyCapability>()`; its id must start with the plugin id.

- A breaking change to the client interface is a new version, registered next to the old one. Nodes and connection types move over independently.
- Registration fails at startup when two capabilities share an id and version, two capabilities share a client interface, a feature id repeats, or a connection type provides a capability or feature that isn't registered.

### Connection types

```csharp
public void Configure(ITessraPluginBuilder plugin) => plugin.AddConnectionType<PagerConnection, PagerConnectionType>();

public sealed class PagerConnection : ConnectionTypeDescriptor<PagerConnection.Settings>
{
    public sealed record Settings(
        [property: Setting("Token"), Required, Secret, MaxLength(200)] string Token);

    public override string Id => "example.pager.webhook";
    public override string Name => "Pager";
    public override IReadOnlyList<ProvidedCapability> Provides => [new(Notify.CapabilityId, 1)];

    protected override Uri? EndpointOf(Settings settings) => new("https://pager.example.com");
}

public sealed class PagerConnectionType : IConnectionType<PagerConnection.Settings>
{
    public object CreateClient(ConnectionContext<PagerConnection.Settings> connection, Capability capability) => new Client(connection);

    public async Task<ConnectionTestResult> TestAsync(ConnectionContext<PagerConnection.Settings> connection, CancellationToken ct)
    {
        using var response = await connection.Http.GetAsync("https://pager.example.com/me", ct);
        return new ConnectionTestResult([new(ConnectionChecks.Auth, "Token", response.IsSuccessStatusCode ? CheckStatus.Passed : CheckStatus.Failed)]);
    }

    private sealed class Client(ConnectionContext<PagerConnection.Settings> connection) : INotifyClient
    {
        public async Task<NotifyResult> SendAsync(Notification notification, CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://pager.example.com/send") { Content = JsonContent.Create(new { text = notification.Text }) };
            request.Headers.Authorization = new("Bearer", connection.Settings.Token);
            using var response = await connection.Http.SendAsync(request, ct);
            await Outbound.EnsureSuccessAsync(response, ct);
            return new NotifyResult(null);
        }
    }
}
```

- **Settings work like node settings**, plus `[Secret]`: secret values are encrypted at rest, never sent back to the browser, and redacted from test results, step errors and outputs. `EndpointOf` is shown to the user as where data goes; never put a secret in it.
- **Use only `connection.Http`.** It is the guarded outbound client: public addresses only (unless an admin allowed private networks for the connection), no proxies, at most 3 redirects, 256 KiB requests, 1 MiB responses, the type's `Timeout` (default 10 s, at most 5 minutes), and the connection's usage limits. It counts every request, retries and tests included. AI clients report tokens with `connection.Usage.ReportTokens`, passing `null` for counts the provider doesn't give.
- **Map failures with `Outbound`.** `Outbound.EnsureSuccessAsync` turns a response into the standard codes (`provider_throttled` waits, `connection_auth_failed`, `provider_rejected`, `provider_error`), and the engine maps network exceptions the same way. Use them so every connection fails alike.
- **`TestAsync` must not change anything outside.** Report each part separately with the `ConnectionChecks` ids (`reachable`, `auth`, `model`, `feature:<id>`), using `Skipped` for what can't be checked. Return `DetectedFeatures` for features the test found; they are merged into the connection.
- Override `FeaturesOf` when the settings decide which features a connection has, as the webhook's *receiver deduplicates* switch does.

### Nodes that use connections

```csharp
[property: Setting("Connection"), Required, Connection(Notify.CapabilityId)] ConnectionRef Connection
```

`[Connection(capability, version) { Features = [...] }]` filters the editor's picker and makes validation report `connection_unavailable`, `connection_wrong_capability` and `connection_missing_feature`. In the executor, `await step.Connections.GetAsync<INotifyClient>(s.Connection, ct)` returns the client after checking the owner, capability and features again.

Nodes that change something outside declare `ExternalMutation = true`, and nodes that send content out for processing declare a `DataTransmitted` other than `None`. Tests skip such nodes and return typed placeholders unless the user turns on the matching switch.

**Call `step.BeginExternalAsync(ct)` right before the request that changes something.** From then on, a failure that leaves the outcome unclear (`connection_timeout`, `provider_error`, a broken connection, or a `NodeException` with `Uncertain = true`) is not retried for an unsafe node: the step waits for the user to confirm. Pass `keyed: true` when the receiver drops repeats of `step.IdempotencyKey`; the step is then retried as usual.

## Testing

Tests can load a plugin directly with `services.AddTessraPlugins(configuration, typeof(MyPlugin))` in `TessraFactory.ExtraServices`, and drive jobs with `JobRunner.ClaimAsync` and `RunAsync`. See `backend/Tessra.Tests/ProcessingTests.cs`, and `WorkflowTests.cs` for nodes.
