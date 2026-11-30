# Automation workflows

- **Status:** Draft design for 0.3. Nothing here is built yet.
- **Date:** 2026-11-30
- **Decision record:** [ADR 0012](adr/0012-automation-workflows.md)

A workflow is a trigger followed by a graph of steps. Each step is a node supplied by a plugin, built in or community, and each step runs as a job on the durable queue (ADR 0009), so a step retries on its own, a broken step never blocks the server, and every run has a step-by-step history.

There are two kinds of workflow, built from the same nodes:

- **Intake workflows** sit between receiving an upload and saving it. A run starts with "File received" and the file only reaches the library through a "Save file" step. In between, anything can happen: strip EXIF, crop, convert, read text, ask an AI what the image shows, and then save the result, the original, or both, into whatever folder fits, with tags, fields and attached text.
- **Library workflows** react to things that happen to saved files (tagged, moved, a schedule, a manual run) and act on them.

This document fixes what plugin authors and the editor will depend on: the definition format, the node contract, the data passed between steps, how file content flows through a run, connections to outside services, custom data on files, branching, execution, retries and security limits. Decisions made in review and the remaining open questions are at the end.

## Goals

- **Open-ended.** New capabilities (an AI provider, a crop algorithm, an OCR engine, a notification service) arrive as plugins that add nodes and connection types. Core never needs to know about them.
- **Shape uploads before they land.** A screenshot from ShareX can lose its EXIF, be trimmed, be described by an AI, and land in `Screenshots/2026-11` with tags and its text attached, without the unprocessed file ever being stored or served.
- **Richer data on files.** Workflows (and people) can attach typed fields and text to files, and that data is searchable, filterable and usable by later steps.
- **Branching from the first release.** Conditions decide which steps run next, branches can join, and a branch can save its own file.
- **One node contract for every step.** Built-in nodes use the same contract as community nodes.
- **Safe to repeat and diagnosable.** Delivery is at least once and nodes are written so a repeat does no harm. A user can see why a run did what it did and retry it.

## Non-goals

- A general automation platform. Workflows are about files and the things around them. They never run user-supplied code.
- Code nodes, expression languages, loops and recursion. Values are references and simple templates (see [Values and templates](#values-and-templates)).
- Loading plugins at runtime. Nodes and connection types are compiled in (ADR 0010). External workers are a later, separate contract (PROJECT.md §11).
- Parallel execution inside one run. Branches run one step at a time, in a fixed order. Many runs can still run at once.

## Concepts

| Term | Meaning |
| --- | --- |
| Workflow | A named automation owned by one user, enabled or disabled, of kind `intake` or `library`. |
| Revision | An immutable, validated copy of a workflow's definition. Saving makes a new revision; a run always uses the revision it started with. |
| Trigger | The first node of a workflow. It decides which events start a run and what the run starts with. |
| Node type | A kind of step registered by a plugin, such as `tessra.core.add-tags`, with a version. |
| Step | One use of a node type in a workflow, with its own id and settings. |
| Port | A named exit of a step. Most steps have one (`next`); a condition has `true` and `false`. |
| Edge | A link from a step's port to the next step. |
| Run | One execution of a revision for one event. |
| Step run | One step's execution within a run: state, attempts, outputs, error, timing. |
| Working file | File content in progress inside a run: bytes in staging plus a name and type. Not in the library and never served. |
| Subject | The library file a step acts on. In a library workflow it's the file that triggered the run; in an intake workflow it's the file a Save step produced. |
| Connection | A configured outside service (an AI provider, a Discord webhook, an S3 bucket) that nodes use. Set up once, used by any workflow. |
| Field | A typed piece of custom data on a file, such as `camera`, `topic` or `invoice-total`. |
| Attachment | Named content attached to a file, such as OCR text, an AI description or a transcript. |

## Definition format

Definitions are stored as canonical JSON. The editor is the normal way to change them; import and export use the same JSON. This intake workflow strips metadata from every ShareX image, asks an AI for a topic, saves the cleaned image into a folder for that topic, and keeps the uncropped original only for wide screenshots:

```json
{
  "schemaVersion": 1,
  "kind": "intake",
  "trigger": {
    "type": "tessra.core.file-received@1",
    "settings": { "sources": ["sharex"], "mimeTypes": ["image/*"] }
  },
  "steps": [
    { "id": "clean", "type": "tessra.images.strip-metadata@1", "settings": {} },
    { "id": "trim", "type": "tessra.images.auto-crop@1", "settings": { "content": { "ref": "steps.clean.content" } } },
    {
      "id": "describe",
      "type": "tessra.ai.classify@1",
      "settings": {
        "connection": "0193…",
        "content": { "ref": "steps.trim.content" },
        "categories": ["Code", "Receipts", "Games", "Other"],
        "describe": true
      }
    },
    {
      "id": "save",
      "type": "tessra.core.save-file@1",
      "settings": {
        "content": { "ref": "steps.trim.content" },
        "primary": true,
        "folderPath": "Screenshots/{{ steps.describe.category }}",
        "createMissing": true,
        "tags": ["screenshot"],
        "fields": { "topic": { "ref": "steps.describe.category" } },
        "attachments": [{ "name": "Description", "text": { "ref": "steps.describe.description" } }]
      }
    },
    {
      "id": "is-wide",
      "type": "tessra.core.condition@1",
      "settings": { "rules": [{ "value": { "ref": "trigger.content.width" }, "operator": "gte", "operand": 3000 }] }
    },
    {
      "id": "keep-original",
      "type": "tessra.core.save-file@1",
      "settings": {
        "content": { "ref": "steps.clean.content" },
        "folderPath": "Screenshots/Originals",
        "createMissing": true
      }
    },
    {
      "id": "notify",
      "type": "tessra.discord.post@1",
      "settings": { "connection": "0194…", "content": "New screenshot: {{ steps.save.shareUrl }}" },
      "onError": "continue"
    }
  ],
  "edges": [
    { "from": "trigger", "to": "clean" },
    { "from": "clean", "to": "trim" },
    { "from": "trim", "to": "describe" },
    { "from": "describe", "to": "save" },
    { "from": "save", "to": "is-wide" },
    { "from": "is-wide", "port": "true", "to": "keep-original" },
    { "from": "is-wide", "port": "false", "to": "notify" },
    { "from": "keep-original", "to": "notify" }
  ],
  "options": { "maxConcurrentRuns": 4, "onFailure": "save-received" }
}
```

- `kind` is `intake` or `library`. It decides which triggers and which nodes are allowed.
- `type` is a node type id and a major version, `id@version`. A revision pins the version it was saved with.
- A step `id` is unique in the workflow, lowercase letters, digits and dashes. It never changes once a step exists, because run history and references use it. `name` is the label shown in the editor.
- An edge without `port` uses the step's only port, `next`.
- `onError` is `fail` (the default), `continue` or `route` (see [Errors](#errors)).
- Unknown top-level fields are rejected. Unknown fields inside `settings` are rejected by the node's schema.
- The JSON Schema for this format is published at `docs/schemas/workflow-v1.json` when stage 1 is built. A change that old definitions can't satisfy is a new `schemaVersion` with an automatic upgrade.

### Validation

Saving runs every check below and refuses the revision when one fails. A workflow can be saved as a disabled draft with problems, but only a valid revision can be enabled.

- Exactly one trigger of the workflow's kind, and every step reachable from it.
- No cycles. Edges only point to steps; no edge leaves a port the node doesn't declare.
- Every node type and version is registered, its plugin is enabled, and it's allowed in this kind of workflow.
- Settings pass the node's schema. References point to values that exist and have a compatible type. Connections exist, belong to the owner and are of the type the node asks for.
- A reference to a step that is not on every path to the referencing step is allowed but flagged in the editor: the value is empty when that step was skipped.
- Intake: at most one Save step is marked primary, and the editor warns when some path through the workflow saves nothing (the run's `onFailure` then applies).
- Limits: at most 50 steps and 100 edges, definitions at most 256 KiB.
- The owner may use every node in it (some nodes are for administrators only).

## Values and templates

Settings are where values come from. A setting that the node's schema marks as bindable takes one of three forms:

| Form | Example | Meaning |
| --- | --- | --- |
| Literal | `"screenshot"`, `1920`, `true` | The value itself. |
| Reference | `{ "ref": "steps.ocr.text" }` | A value from the run, keeping its type. |
| Template | `"Shots/{{ file.createdAt \| date: 'yyyy' }}"` | A string with placeholders. Any string containing `{{` is a template. |

### What a run can read

| Path | Value |
| --- | --- |
| `trigger` | What the trigger produced, frozen when the run started. `trigger.content` in an intake run, `trigger.file` in a library run. |
| `file` | The current subject, loaded fresh before each step. After a rename step, `file.name` is the new name. Empty in an intake run until a Save step has run. |
| `steps.<id>` | The outputs of an earlier step. Empty when the step was skipped or has not run. |
| `run` | `run.id`, `run.startedAt`, `run.workflowName`, `run.test`. |
| `owner` | `owner.id`, `owner.username`. Never email addresses or credentials. |

A **file** value has `id`, `name`, `originalName`, `extension`, `mimeType`, `category` (image, video, text and so on, as the library shows), `size`, `createdAt`, `takenAt`, `width`, `height`, `folder` (`id`, `name`, `path`), `tags` (names), `fields` (by key), `attachments` (names and kinds) and `source` (`web`, `sharex`, `api`, plus `tokenName` for token uploads). Shares are never readable from `file`; a step that creates a share outputs its URL.

A **content** value (a working file) has `name`, `extension`, `mimeType`, `category`, `size`, `sha256`, `width`, `height`, `takenAt` and `source`. Its bytes are only reachable by nodes, through the content API.

### Types

`string`, `number`, `boolean`, `datetime` (UTC), `duration` (ISO 8601), `string[]`, `content`, `file`, `folder`, `object` (JSON, bounded). `content`, `file` and `folder` values are passed between steps as ids and loaded by core when a step needs them, so a stale or other user's id never leaks data: core checks ownership on load.

### Templates

A template is text with `{{ path | filter: arg }}` placeholders. There is no logic, no loops and no function calls; the only operations are these filters:

`date: 'format'` (.NET custom format, invariant culture, UTC unless `tz` is set on the workflow), `lower`, `upper`, `slug`, `truncate: n`, `replace: 'a', 'b'`, `default: 'text'`, `size` (human-readable bytes), `join: ', '`.

A missing value renders as an empty string and the run log notes it. Templates render to at most 4 KiB. Rendered text is data: a template that renders a folder path is still checked by the folder name rules, and one that renders a URL is still checked by the outbound HTTP rules.

## Intake workflows

### From upload to run

1. An upload arrives by any route (single request, upload session, ShareX). Tessra streams it to staging, detects its type and hashes it, as today.
2. Tessra picks the intake workflow for it: the first enabled intake workflow, in the order the user arranged them, whose "File received" filters match (source, token, MIME type, size). Only one intake workflow handles an upload, because each one decides where its files are saved.
3. **No match:** the upload commits exactly as it does today.
4. **Match:** in one transaction Tessra reserves the primary file (a `Pending` file row with its id, deletion token and, when asked for, share link), records the run with the staged upload as its first working file, and queues the first step. The upload response returns at once with the reserved file's links.
5. The run's steps transform content, read it, and save files. Saved files are ordinary library files: processors (thumbnails) run on them, library workflows can react to them, and later steps in the same intake run can act on them as the subject.

### What the uploader gets back

The response comes back before the workflow finishes, with the final link of the primary file. Until the primary Save step runs, the file is `Pending`:

- The share page shows a short "processing" state and refreshes.
- Raw and direct links (what ShareX pastes and what Discord embeds) wait up to 20 seconds for the file to be saved, then answer `503` with `Retry-After`.
- The library shows the file with a processing badge, linked to the run.
- Nothing from the unprocessed upload is ever served through these links. They only ever serve what the primary Save step saved.

If the run ends without the primary Save step having run (it failed, was canceled, or took a branch that saves something else), the workflow's `onFailure` decides:

- `save-received` (default): the received file is saved as the primary file, unchanged, in the upload's folder, and the run is marked failed so the user sees it.
- `discard`: nothing is saved; the reserved links answer `404`. For workflows whose point is privacy (stripping EXIF before anyone sees the file).

A branch that skips the primary Save but saves a different file can mark that Save step as `primary` too; validation makes sure at most one primary Save can run on any path.

### Working files

- A working file is staged bytes under the data directory's temp folder, plus a name and a detected type. Working files are never in the library, never served and never backed up.
- Content nodes (strip metadata, crop, resize, convert, compress, watermark) take a `content` value and return a new one. They never change their input, so branches can share a working file and each go their own way: one branch saves the cropped image, another the original.
- Tessra detects the type of every new working file from its bytes, as it does for uploads.
- Limits per run: at most 10 working files and 4 times the received size in total (configurable). All of a run's working files are deleted when it ends; the existing staging prune job removes any left behind by a crash.

### Save file

The Save step turns a working file into a library file. Settings: the content, name (template, extension kept by default), folder or folder path template with create missing, tags, fields, attachments, share link and expiry, and `primary`. Outputs: `file`, plus `shareUrl` when a link was made.

- Saving is the same commit as an upload: blob stored, SHA-256 checked, `file.uploaded` written with `origin`, processors queued.
- Each Save step saves at most one file per run, keyed by run and step, so a repeat after a crash finds the file it already saved.

## Library workflows

A library workflow starts from something that happens to a saved file, or from a schedule, manual run or webhook. The file is the run's subject. Library workflows can also work with content: "Load content" turns the subject into a working file, content nodes transform it, and Save file stores the result as a new file (a cropped copy next to the original, for example).

Replacing a saved file's content in place needs file versions, which Tessra doesn't have yet. It's planned for stage 3 with a "Replace content" step that keeps the old content as a previous version. See the open questions.

## Triggers

A trigger is a node with kind `trigger`. It names the events it listens to, filters them, and turns a matching event into the run's starting values. Plugins can add triggers for their own events.

| Trigger | Workflow kind | Starts a run when | Settings |
| --- | --- | --- | --- |
| File received | intake | An upload arrives (see above) | Sources (web, ShareX, API, specific tokens), MIME types (`image/*`), size range |
| File ready | library | A file is saved and its processors have finished, or 2 minutes have passed | Same filters, plus folder (and subfolders) |
| File uploaded | library | A file is saved, before processors run | Same filters; `width`, `height` and `takenAt` may be empty |
| Tag added | library | A tag is added to a file | Tags, folder |
| Field changed | library | A field on a file is set or changed | Fields, folder |
| File moved into folder | library | A file is moved into a folder | Folder, include subfolders |
| Manual | library | The user runs the workflow on files from the Files page, the inspector or Ctrl+K | Optional MIME filter that limits where it is offered |
| Schedule | library | An interval or a daily or weekly time passes | Interval or time and days, time zone; optionally a file query (see below) |
| Webhook | library | A `POST` arrives at the workflow's secret URL | None; the URL is shown once and can be regenerated |

- **File ready is the default** for new library workflows, because conditions on dimensions or date taken need processors to have finished. It needs a new `file.processed` event, written when the last processor for a file reaches a final state.
- **One run per file.** A schedule trigger with a file query ("files in Inbox older than 30 days", "files where `topic` is empty") starts one run for each matching file, at most 1,000 per firing; the rest wait for the next one. A schedule without a query starts one run with no subject.
- **Webhook** requests need the secret in the URL path, are limited to 64 KiB of JSON and 60 requests a minute per workflow, and the JSON becomes `trigger.body`. They never carry a file in stage 1.
- **Events need more context than they carry today.** Upload events gain `source` and `tokenId`; every event written by a workflow step gains `origin` (`workflowId`, `runId`, `depth`). See [Loops](#loops).

## Data on files

Folders and tags aren't enough for what workflows produce. Two additions give files open-ended, structured data that the rest of Tessra understands.

### Fields

- Each user defines their fields under Settings > Fields: a key (`topic`), a label, and a type: text, long text, number, date, yes/no, choice (a fixed list), list of text, or link.
- Plugins can declare fields their nodes write (the OCR plugin declares `ocr-language`), which the user adds with one click instead of typing them.
- Files carry values for any of the owner's fields. The inspector shows them and lets the user edit them.
- Fields are filters in the Files page (in the URL, like tags: `field.topic=Receipts`), sortable where the type allows, readable in workflows as `file.fields.topic`, and settable by the Set field and Save file steps.
- Setting a field writes a `file.field-changed` event, so workflows can chain on them.

### Attachments

- An attachment is named content on a file: OCR text, an AI description, a transcript, extracted PDF text, a JSON result from some service. Each has a name, a kind (`text`, `markdown` or `json`), the node that made it, and its content (up to 1 MiB, stored as a blob).
- Text and Markdown attachments are indexed for search (SQLite FTS5) together with names and fields, so searching "invoice 4471" finds a screenshot by its OCR text.
- The inspector shows attachments in their own section, with copy and download.
- Attachments follow the file: same access rules, trashed, restored and deleted with it, included in backups.
- Workflows add them through Save file or Add attachment, and read them as `file.attachments.<name>`.

### Folders from content

Steps that choose folders from what a file contains (an AI topic, a field, OCR text) use either a path template under a root folder ("`Sorted/{{ steps.describe.category }}`", create missing) or a mapping table (category → folder, with a fallback). Template paths are checked with the folder name rules and can't escape the root. AI output is never used as a path on its own: classification nodes return one of the categories the user listed, or `Other`.

## Connections

A connection is an outside service, set up once and used by any number of workflows: an AI provider, a Discord webhook, an SMTP server, an S3 bucket, an HTTP API with a key.

- **Plugins add connection types.** A type has an id (`tessra.ai.openai-compatible`), a settings record (with secret fields marked), a capability, and a "Test connection" check. The settings form is generated the same way as node settings.
- **Capabilities let any node use any provider.** Nodes ask for a capability, not a type. The `ai.chat` capability is an interface (`IAiChat`: messages in, text or JSON that matches a schema out, optional images), so an "AI classify" node works with OpenAI, Anthropic, Ollama or any community provider that implements it. Other capabilities start small (`notify`, `http`) and grow as plugins need them.
- **Secrets live only in connections.** Secret fields are encrypted with ASP.NET Data Protection keys kept in the data directory (and included in backups, so restores keep working), never shown again after saving, decrypted only for the step that uses them, never stored in run records, and redacted from logs, errors and outputs.
- **Connections are per user.** Administrators can also create shared connections (a house Ollama server) that every user can use but not see the secrets of.
- **What leaves the server is visible.** An AI connection states its endpoint and whether it is local. Nodes that send file content or text to a connection say so in the editor ("sends the image to OpenAI").
- Exports replace connections with placeholders. An import opens as a disabled draft that lists the nodes, connections and destinations it needs.

## Nodes

### Kinds

| Kind | Does | Effects | Examples |
| --- | --- | --- | --- |
| `trigger` | Starts runs | None | File received, file ready, schedule, webhook |
| `condition` | Picks the next port | None | Condition, switch |
| `transform` | Computes values | None or external | Set values, format text, AI classify, OCR |
| `content` | Makes a new working file from one | None | Strip metadata, crop, resize, convert |
| `action` | Changes Tessra or the outside world | Internal or external | Save file, add tags, move, share, webhook, Discord |
| `control` | Changes how the run proceeds | None | Wait, stop |

`Effects` is declared by the node and drives retries, test mode and limits: `none` (safe to run any number of times), `internal` (changes Tessra through core services), `external` (talks to the network).

### Contract

The contracts go in `Tessra.Plugins` beside jobs and processors. Plugins register nodes and connection types in `Configure`:

```csharp
public void Configure(ITessraPluginBuilder plugin)
{
    plugin.AddNode<PostToDiscordNode>();
    plugin.AddConnectionType<DiscordWebhookConnection>();
}
```

```csharp
public sealed class PostToDiscordNode : WorkflowNode<PostToDiscordNode.Settings>
{
    public sealed record Settings(
        [property: Connection("tessra.discord.webhook")] Guid Connection,
        [property: Bindable, Multiline, MaxLength(2000)] string Content);

    public override string Id => "tessra.discord.post";
    public override int Version => 1;

    public override NodeDescriptor Describe() => new()
    {
        Kind = NodeKind.Action,
        Effects = NodeEffects.External,
        Name = "Post to Discord",
        Description = "Sends a message to a Discord channel.",
        Icon = "i-lucide-message-square",
        Outputs = [new("messageId", ValueType.String)],
        Retry = new RetryPolicy(MaxAttempts: 5),
    };

    public override async Task<NodeResult> ExecuteAsync(NodeContext<Settings> step, CancellationToken ct)
    {
        if (step.DryRun)
        {
            return NodeResult.Next(new { messageId = (string?)null }, $"Would post: {step.Settings.Content}");
        }
        var webhook = await step.Connections.GetAsync<DiscordWebhookConnection.Settings>(step.Settings.Connection, ct);
        using var response = await step.Http().PostAsJsonAsync(webhook.Url + "?wait=true",
            new { content = step.Settings.Content }, ct);
        ...
        return NodeResult.Next(new { messageId = id });
    }
}
```

What a node supplies:

- **`Id`**: lowercase and dot-separated, starting with the plugin id (ADR 0010). Never reused for something else.
- **`Version`**: the major version. Raise it when settings, outputs or ports change in a way old definitions can't use. Changes that keep old definitions working (a new optional setting, a new output) keep the version.
- **`Describe()`**: kind, effects, which workflow kinds it can be used in (both by default), name, description, icon (a Lucide icon name; nodes can't supply images or HTML), outputs with types, ports, retry policy, timeout (default 2 minutes, at most 10), concurrency limit, the fields it may write, and whether it is for administrators only.
- **Settings**: a record. Tessra generates the JSON Schema and the editor form from it, using attributes for labels, help text, enums, ranges, lengths, `Bindable`, `Multiline` and pickers (`FolderPicker`, `TagPicker`, `FieldPicker`, `TokenPicker`, `Connection(typeOrCapability)`). Only a documented subset of JSON Schema is supported, so every schema has a form.
- **Ports**: fixed, or derived from settings for a switch (`NodeDescriptor.PortsFor(settings)`, one port per case plus `default`).
- **`ExecuteAsync`**: receives resolved settings (references and templates already replaced) and returns a `NodeResult`.
- **`UpgradeSettings(fromVersion, JsonObject)`** (optional): turns settings saved with an older major version into current ones, so older revisions keep running. A node that drops an old version without an upgrade marks those workflows as needing attention instead of failing silently.

What Tessra gives a node in `NodeContext`:

- `RunId`, `StepId`, `Attempt`, `IdempotencyKey` (`{runId}:{stepId}`, the same on every attempt), `DryRun`, `OwnerId`, `Deadline`.
- `Subject`: the current library file, or null.
- `Content`: the content API. Opens a `content` value as a seekable stream, and creates a new working file from a stream (`await step.Content.CreateAsync(stream, name, ct)`), enforcing the run's limits.
- `Files`: the library API, scoped to the owner. Reads files, their content, fields and attachments, and performs core actions (save, tag, untag, set field, attach, move, create folder path, rename, share, trash). It checks ownership and state on every call, writes events with the run's `origin`, and makes each action a no-op when it is already done.
- `Connections`: loads a connection's settings, with secrets decrypted, or a capability (`GetAsync<IAiChat>(id)`), after checking that the owner may use it.
- `Http()`: an `HttpClient` that enforces the outbound rules (see [Security](#security)).
- `Log(message)`: a line in the step's run log, at most 8 KiB per step.
- `Services`: the job's scope, for the plugin's own services.

What a node returns:

- `NodeResult.Next(outputs)` or `NodeResult.Port("true", outputs)`.
- `NodeResult.Wait(until, outputs)`: the run continues at that time, used by Wait and by nodes polling a slow external job.
- `NodeResult.Stop(reason)`: the run ends as succeeded, remaining steps skipped.
- Outputs are serialized to JSON, checked against the declared outputs and limited to 64 KiB per step. Larger text (OCR of a long document) is returned as a working attachment, which a later step saves onto a file, and is passed between steps as a reference.

Failures: throw `NodeException(code, message, retryable)`. Any other exception counts as retryable. Error messages are stored and shown, so they must not contain secrets; Tessra also redacts known secret values from them.

Content nodes must protect themselves against hostile input the same way file processors do: check pixel counts before decoding, and set limits on anything that can grow.

### Built-in nodes

All in a `Tessra.Plugins.Core` plugin (`tessra.core`) unless noted. Image nodes extend the existing `Tessra.Plugins.Images` plugin. Discord and AI are their own plugins, so they read as community-style examples.

| Node | Kind | Settings → outputs | Stage |
| --- | --- | --- | --- |
| File received | trigger | Filters → `content` | 1 |
| File ready, file uploaded, tag added, field changed, moved into folder, manual | trigger | Filters → `file` | 1 |
| Condition | condition | Rules → ports `true`, `false` | 1 |
| Switch | condition | Value, ordered cases → one port per case, `default` | 1 |
| Set values | transform | Named values → those values | 1 |
| Save file | action, internal | Content, name, folder, tags, fields, attachments, share, primary → `file`, `shareUrl` | 1 |
| Load content | transform | File → `content` | 1 |
| Add tags / remove tags | action, internal | Tags (create missing) → `tags` | 1 |
| Set field | action, internal | Field, value → value | 1 |
| Add attachment | action, internal | Name, kind, text → none | 1 |
| Move to folder | action, internal | Folder, path template under a root, or mapping → `folder` | 1 |
| Rename | action, internal | Name template, keep extension → `name` | 1 |
| Create share link | action, internal | Expiry → `url`, `expiresAt` | 1 |
| Move to trash | action, internal | None | 1 |
| Wait | control | Duration or until a time → none | 1 |
| Stop | control | Reason → none | 1 |
| Strip metadata (`tessra.images`) | content | Keep orientation, keep color profile → `content` | 1 |
| Auto-crop (`tessra.images`) | content | Trim uniform borders, tolerance; or a fixed box → `content` | 1 |
| Resize, convert, compress (`tessra.images`) | content | Size, format (WebP, PNG, JPEG, AVIF), quality → `content` | 1 |
| Send webhook | action, external | HTTP connection or URL, method, headers, JSON body template, include file → `status`, `body` | 1 |
| Post to Discord (`tessra.discord`) | action, external | Connection, content, attach image → `messageId` | 1 |
| AI classify (`tessra.ai`) | transform, external | `ai.chat` connection, content or text, categories, describe → `category`, `confidence`, `description`, `topics` | 2 |
| AI extract (`tessra.ai`) | transform, external | `ai.chat` connection, content or text, fields to extract → values by field | 2 |
| AI providers (`tessra.ai`) | connection types | OpenAI-compatible (covers Ollama, LM Studio, OpenRouter), Anthropic | 2 |
| OCR (`tessra.ocr`, sidecar) | transform, external | Content, language → `text`, `confidence` | 3 |
| Watermark, redact regions (`tessra.images`) | content | Text or image, position → `content` | 3 |
| Replace content | action, internal | File, content → `file` (new version) | 3 |

Heavy or native work stays out of the main image: OCR and similar nodes call a sidecar worker, and the node itself is still a compiled-in C# class. A node descriptor is plain data, so the same descriptor can later describe a node served by an external worker over the tier 2 protocol without changing the editor or the engine.

## Branching

- A run starts at the trigger. Each step, when it finishes, activates the edges leaving the port it chose. A condition activates `true` or `false`; other steps activate `next`.
- **A step runs once all its incoming edges are settled and at least one was activated.** An edge is settled when its source step has finished (activated or not) or was skipped. A step with every incoming edge settled and none activated is skipped, and its outgoing edges are settled without being activated. This lets branches join again: in the example, `notify` runs after `keep-original` on the wide path and straight after the condition on the other.
- **One step at a time.** When several steps are ready, they run in a fixed order: by depth from the trigger, then by their position in `steps`. A run's result never depends on timing.
- **Branches can save their own files.** Two Save steps on two branches (or one after the other) give two library files from one upload.
- A run ends when no step is ready or running.

### Conditions

A condition is a list of rules joined by `all` or `any`, and rules can be grouped one level deep. A rule is a value (usually a reference), an operator and an operand.

| Type | Operators |
| --- | --- |
| string | equals, not equals, contains, starts with, ends with, matches glob, matches regex, is empty |
| number, datetime | equals, greater than, less than, between, is empty; datetimes also "older than" and "newer than" a duration |
| string[] | contains, contains any, contains all, is empty |
| boolean | is true, is false |
| content, file | MIME type matches, category is; files also in folder (and subfolders), has tag, has field, has attachment |

Comparisons on strings are case-insensitive unless the rule says otherwise. An empty value fails every rule except "is empty" and "not equals". Regular expressions use .NET's non-backtracking engine with a 50 ms limit.

## Execution

### From event to run

Intake runs start inside the upload's commit, as described in [Intake workflows](#intake-workflows). Library runs start from events:

1. Core writes an outbox event in the same transaction as the change, as today.
2. The dispatcher queues one `workflow.dispatch` job per event type that has an enabled workflow listening.
3. That job loads the enabled workflows whose trigger listens to the event, runs each trigger's filter, and for every match inserts a `WorkflowRun` and the job for its first step in one transaction. A unique index on (workflow, event) means a repeated dispatch starts nothing new.
4. Disabled workflows, workflows of disabled users and events about trashed or deleted files start nothing.

### Steps as jobs

Every step that runs is one `workflow.step` job, payload `{ runId, stepId }`, dedup key `wf:{runId}:{stepId}`. The handler:

1. Loads the run, the revision and the outputs of earlier steps, and stops if the run is no longer running.
2. Resolves the step's settings, loads the subject, and checks it still exists and is active.
3. Calls the node with a timeout. Steps with no effects that follow (conditions, transforms) run in the same job, so a branch costs no extra queue round trip. Content steps run in the same job too unless they declare a long timeout. Steps with effects, and any Wait, get their own job.
4. In one transaction, fenced by the job's lease token (ADR 0009): records the step run, settles edges, inserts jobs for the steps that became ready, and finishes the run if nothing is left.

Intake runs go ahead of library runs in the queue, so uploads are saved promptly when the queue is busy.

### States

| Run | Meaning |
| --- | --- |
| `queued` | Created, first step not started. |
| `running` | Has a step running or ready, or is waiting. |
| `succeeded` | Every reached step succeeded or continued past an error. |
| `failed` | A step failed with `onError: fail`, or an intake run ended without saving its primary file. |
| `canceled` | Canceled by the user, or the subject was trashed or deleted mid-run. |

Step runs are `pending`, `running`, `waiting`, `succeeded`, `failed`, `skipped` or `canceled`, and record the node version, chosen port, attempts, outputs, error code and message, log and timing.

### Concurrency and limits

| Limit | Default | Setting |
| --- | --- | --- |
| Runs in progress per workflow | 4 (more wait in `queued`) | Per workflow |
| Runs in progress per user | 20 | `Tessra:Workflows:MaxRunsPerUser` |
| Steps run per run | 200 | Fixed |
| Run lifetime, including waits | 30 days for library runs, 1 hour for intake runs | `Tessra:Workflows:MaxRunLifetime`, `MaxIntakeRunLifetime` |
| Step timeout | 2 minutes, node may declare up to 10 | Per node |
| Step outputs | 64 KiB | Fixed |
| Working files per run | 10, and 4 times the received size | `Tessra:Workflows:MaxWorkingFiles`, `MaxWorkingBytesFactor` |
| Chain depth (see [Loops](#loops)) | 3 | `Tessra:Workflows:MaxChainDepth` |
| Per node type | Declared by the node (for example 1 for local AI) | Per node |

The job queue doesn't yet have per-type limits or priorities (ADR 0009); stage 1 adds both for workflow steps.

### Loops

Workflow steps change files, and those changes write events that can start runs. To keep that useful but bounded:

- Every event written by a step carries `origin` with the run's workflow and depth.
- A workflow never starts from an event its own runs caused.
- A run started by a workflow-caused event has depth one more than its cause, and an event at the maximum depth starts nothing. The run log says so.
- Files saved by an intake run start library workflows at depth 1.
- Core actions that change nothing (adding a tag that is there) write no event.

### Changing a workflow while it runs

- Saving makes a new revision. Runs already started keep their revision; new runs use the new one.
- Disabling stops new runs. Runs in progress finish unless the user also chooses "Cancel runs in progress"; canceled intake runs apply their `onFailure`.
- Deleting a workflow cancels its runs and keeps their history until history retention removes it.
- Deleting a user deletes their workflows, runs, connections, fields and working files.

## Retries and safe repeats

- **Each step retries on its own**, with the node's retry policy (attempts and backoff, overridable per step), on top of the queue's backoff with jitter. Steps already succeeded are never run again within a run.
- **Retryable or not.** Timeouts, network failures, `5xx` and `429` responses and storage errors retry. Invalid settings, a missing folder that may not be created, permission failures and `4xx` responses don't.
- **Idempotency key.** Every attempt of a step gets the same `IdempotencyKey`. Core actions are checks before acting (tag present, already in that folder, already saved by this step), so a repeat is a no-op. Content nodes write their output under the key, so a repeat replaces it. External nodes send the key: Send webhook adds `Tessra-Delivery: <key>` and `Tessra-Attempt: <n>`, so receivers can drop duplicates.
- **What can still happen twice.** If the process dies after an external call succeeded but before the result is recorded, that step runs again. The docs say so plainly. Internal actions can't double-apply because of the checks above.
- **Retry a failed run** from the run's page: the failed step and everything after it run again on the same revision, using the stored outputs of the steps before. Intake runs can be retried while their working files still exist (until the run's lifetime ends). **Run again** starts a new run of the current revision with the same trigger values.

### Errors

Per step, `onError` decides what a failure (after its retries) does:

- `fail` (default): the run fails, remaining steps are canceled. Intake runs then apply `onFailure`.
- `continue`: the step is marked failed, its outputs are empty, and the run carries on through `next`.
- `route`: the step gets an extra `error` port, with `steps.<id>.error.code` and `.message`, for steps that handle the failure (for example, save the file with a `needs-review` tag).

## Test mode

From the editor, "Test" runs the current draft with `run.test = true` and `DryRun` set: on a chosen library file for library workflows, or on a chosen or uploaded sample file for intake workflows. Steps with no effects run normally, and content steps run for real on working files, so the editor can show a before-and-after preview of each content step. Steps with effects don't act; they return what they would do ("Would save to Screenshots/Code", "Would post: New screenshot: …"), and later steps see plausible outputs. AI and other external transforms run for real in tests only when the user ticks "Call outside services", since they may cost money. A node that can't describe a dry run reports "Skipped in test" and the test continues with empty outputs. Test runs show in history marked as tests and never start other workflows.

## Run history

- **Automations page:** intake workflows in priority order, then library workflows, each with its trigger, enabled switch, last run and recent failure count.
- **Workflow page:** the editor and a Runs tab: newest first, filter by state, each run showing its subject, trigger, duration and result.
- **Run page:** the graph (or the list in stage 1) with each step's state, chosen branch, timing, attempts, settings as resolved (connection secrets never shown), outputs, previews of working files while they exist, and log, with Retry, Run again and Cancel.
- **Inspector:** a file's runs, including the intake run that saved it, so "why did this move?" has an answer from the file.
- **Operations:** failed workflow steps show with other failed jobs, linked to the run.
- **Retention:** succeeded runs are kept 30 days, failed and canceled ones 90 days (`Tessra:Workflows:SucceededRunRetention`, `FailedRunRetention`), pruned by a recurring job. Fields and attachments follow the file, not the run.

## Security

### Trust

Nodes and connection types are compiled into the server and run with its full trust (ADR 0010). The controls are review before a plugin is added, and a contract that makes the safe path the easy one:

- Nodes reach files, content and connections through `NodeContext`, which is scoped to the run's owner and enforces the same checks as the API. A node that reaches for the database directly is a review failure.
- No node evaluates user-supplied code, expressions or scripts. Templates are the only text processing, and they have no logic.
- Node and connection descriptors are data. Settings forms are generated from schemas; plugins can't inject HTML, scripts or images into the editor.
- Text that comes from files or AI models (OCR output, descriptions, topics) is data. It is passed to AI providers as content, not instructions, and is never used as a URL, path, credential or share setting without the checks that apply to anything a user types.

### Who can do what

- Every user can create workflows, which act only on their own files and run as them. Administrators can't see or run other users' workflows, the same as with files.
- Nodes can be marked administrator-only (for example, outbound HTTP to private networks, or storage routing). Workflows using them only run while their owner is an administrator.
- Intake workflows apply to the owner's own uploads only, whatever token or route they came through.
- A workflow can be run manually or tested only from a signed-in session. API tokens gain a `workflows:run` scope later if a client needs it.

### Outbound HTTP

`NodeContext.Http()` is the only supported way for a node to reach the network:

- `http` and `https` only, on any port, with redirects followed at most 3 times and each hop checked again.
- Private, loopback, link-local and metadata addresses are refused after DNS resolution, unless the administrator allows them (`Tessra:Workflows:AllowPrivateNetworks`) or lists allowed hosts (`Tessra:Workflows:AllowedHosts`). Connections an administrator creates (a house Ollama server) can be marked as allowed to use private addresses.
- 10 second timeout by default (AI connections may set up to 5 minutes), 1 MiB response limit, request bodies limited to 256 KiB unless the node sends file content, a fixed `User-Agent: Tessra/<version>`.
- Sending file content out is a separate, explicit node setting, shown in the editor as "sends the file to …".

### Files

- Unprocessed uploads that go through an intake workflow are never served and never stored in the library unless a Save step or `onFailure: save-received` saves them.
- A saved file's bytes are never changed in place. Content steps make working files; saving makes a new file. Replacing content (stage 3) will keep the previous content as a version.
- Folder paths from templates are split and checked with the folder name rules; `..`, empty segments, paths outside the step's root folder and paths longer than 8 levels are refused.
- Actions on a trashed or deleted subject cancel the run instead of acting.

## Data model

| Table | Columns |
| --- | --- |
| `Workflows` | Id, OwnerId, Kind, Name, Enabled, Priority (intake order), CurrentRevisionId, CreatedAt, UpdatedAt |
| `WorkflowRevisions` | Id, WorkflowId, Number, Definition (JSON), Valid, CreatedAt |
| `WorkflowTriggers` | WorkflowId, EventType (one row per event the enabled revision listens to, for fast dispatch) |
| `WorkflowRuns` | Id, WorkflowId, RevisionId, OwnerId, EventId (unique with WorkflowId), PrimaryFileId, SubjectFileId, State, TriggerData, Depth, Test, CreatedAt, StartedAt, CompletedAt, ErrorCode |
| `WorkflowStepRuns` | RunId, StepId (unique together), NodeType, NodeVersion, State, Port, Attempts, Outputs, ErrorCode, ErrorMessage, Log, StartedAt, CompletedAt |
| `WorkingFiles` | Id, RunId, StepId, Path, Name, MimeType, Size, Sha256, Width, Height, CreatedAt |
| `Connections` | Id, OwnerId (null for shared), Type, Name, Settings (JSON), Protected (encrypted secrets), AllowPrivateNetwork, CreatedAt, UpdatedAt |
| `FieldDefinitions` | Id, OwnerId, Key, Label, Type, Options, PluginId, CreatedAt |
| `FileFields` | FileId, FieldId (unique together), Value (typed columns for text, number, date, boolean), UpdatedAt |
| `Attachments` | Id, FileId, Name (unique per file), Kind, BlobId, Size, NodeType, RunId, CreatedAt |

Intake reserves files in a new `FileState.Pending`, which the library, search and backups skip.

API under `/api/v1/workflows`: list, create, get, save (new revision), validate, enable, disable, reorder (intake), duplicate, delete, export, import, test, run on files; `/api/v1/workflows/{id}/runs`, `/api/v1/workflow-runs/{id}` with retry, rerun and cancel; `/api/v1/workflow-nodes` and `/api/v1/connection-types` (descriptors and schemas for the editor); `/api/v1/connections` with test; `/api/v1/fields`; `/api/v1/files/{id}/fields` and `/api/v1/files/{id}/attachments`. Incoming webhooks at `/hooks/{token}`, outside `/api` so CSRF and session rules don't apply.

## Editor

- **Stage 1, list editor.** Steps are a vertical list of cards in Nuxt UI. A condition card holds a "Yes" and a "No" lane, each a nested list; a switch holds one lane per case. Branches can end or continue below the condition, which covers joins of the common "do this only when" shape. The editor writes the same graph JSON as the canvas will. Workflows with a shape the list can't show (a step joining two unrelated branches) open read-only with a note to use the canvas.
- **Stage 2, canvas.** Drag-and-drop nodes and edges on a canvas, with ports, a minimap, auto-layout and the same settings panel, using Vue Flow (MIT), since Nuxt UI has no graph canvas.
- **Both:** a node picker grouped by kind and plugin, a settings panel generated from the node schema, a value picker that inserts references and template placeholders, inline validation, connection pickers with "New connection", and Test with previews of each content step.
- Node names and descriptions come from the descriptor. Built-in nodes also have keys in `en.json`, which win when present, so built-ins are translatable from day one; community nodes show their own text.

## Stage plan

### Stage 1: engine, intake and data on files (0.3)

- Contracts in `Tessra.Plugins`: `IWorkflowNode`, `WorkflowNode<T>`, descriptors, settings attributes, `NodeContext` with the content, file and connection APIs, `NodeResult`, `NodeException`, `AddNode`, `AddConnectionType`.
- Events: `file.processed`, `file.field-changed`, `source` and `tokenId` on uploads, `origin` on workflow-caused events.
- Engine: tables, dispatcher, step job, branching, retries, `onError`, loops and limits, per-type concurrency and priorities, retention.
- Intake: reserving the primary file, pending links, working files and their limits, Save file, `onFailure`.
- Fields (definitions, values, inspector, Files filters) and attachments (storage, inspector, FTS5 search).
- Connections with encrypted secrets; Discord and generic HTTP connection types.
- Values, references, templates, conditions, outbound HTTP rules.
- Stage 1 nodes in the table above.
- Automations page, list editor, test with content previews, run history, inspector section, manual run from Files.
- Docs: a user guide in `docs/automations.md`, this document updated to match what was built, and `docs/plugins.md` extended with "Writing a node" and "Writing a connection type".
- Exit: the ShareX example above works end to end with a fixed folder in place of its AI step; crash, lease-loss, duplicate-dispatch, retry and pending-link tests pass; a node in a test-only plugin goes through the full contract.

### Stage 2: canvas, AI and more triggers (0.4)

- Canvas editor with joins and auto-layout.
- `tessra.ai` plugin: the `ai.chat` capability, OpenAI-compatible and Anthropic connection types, AI classify and AI extract nodes. Local models (Ollama) first in docs and examples.
- Schedule trigger with file queries, webhook trigger.
- Import and export, duplicate, starter templates ("Clean and sort screenshots", "Describe and tag photos", "Clean up Inbox after 30 days", "Post new uploads to Discord").
- Exit: the full ShareX example, AI step included, works with a local model; a branching, joining workflow can be built and diagnosed in the canvas by someone who hasn't read this document.

### Stage 3: richer nodes (0.4 and later)

- OCR as a sidecar-backed node, with its text saved as an attachment and searchable.
- File versions and Replace content.
- Watermark, redaction, storage routing, more notification and AI nodes.
- The external worker protocol (tier 2), with node descriptors served by workers.
- Exit: a contributor adds a node and a connection type in their own plugin using only `docs/plugins.md`.

## Decisions

Settled 2026-11-30:

1. **Branching from schema version 1.** Branching and joins are in the first schema, replacing PROJECT.md's plan of linear workflows until 0.5.
2. **Who creates workflows.** Every user, for their own files, with administrator-only nodes. Finer-grained permissions can come later.
3. **Default trigger.** "File ready" is the default for new library workflows.
4. **Canvas library.** Vue Flow for the stage 2 canvas.
5. **Workflow-caused events.** They may start other workflows up to depth 3, never the same workflow.
6. **Intake workflows.** Workflows can sit between receiving an upload and saving it, transform its content, and save any number of files from it.
7. **Open-ended data on files.** Files gain user-defined fields and attachments, and outside services are reached through plugin-defined connections.

## Open questions

1. **What the uploader gets back during an intake run.** Proposed: the final link at once, with the link waiting or showing "processing" until the file is saved. The alternative is holding the upload response until the workflow saves the file, which delays ShareX when a step is slow.
2. **Replacing content in place.** When Replace content arrives (stage 3), should existing share links serve the new content? Proposed: yes, with a per-step switch to keep links on the old version.
3. **Private networks.** Proposed: outbound HTTP to private addresses is off by default, with `Tessra:Workflows:AllowPrivateNetworks`, `AllowedHosts` and per-connection approval to open it.
4. **History retention.** Proposed: 30 days for succeeded runs and 90 for failed ones.
5. **Name in the UI.** Proposed: "Automations" in the sidebar and pages, "workflow" for one automation in the docs and API.
