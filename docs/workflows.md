# Automation workflows

- **Status:** Draft design for 0.3, revised after architecture review. Nothing here is built yet.
- **Date:** 2026-11-30
- **Decision record:** [ADR 0012](adr/0012-automation-workflows.md)

A workflow is a trigger followed by a directed acyclic graph of steps. Each step is a node supplied by a plugin, built in or community. Each step runs as its own durable job on the queue (ADR 0009). That means each step retries on its own, a broken step never blocks the server, and every run has a step-by-step history.

There are two kinds of workflow, built from the same engine and nodes:

- **Intake workflows** run between receiving an upload and saving it. A run starts with "File received", and content reaches the library only through a Save file step. In between, steps can strip metadata, crop, convert, read text or classify, and then save the result, the original or both, with folders, tags, fields and attachments. Content that fails processing goes to private quarantine, never to the library unless the user explicitly allows it.
- **Library workflows** react to things that happen to saved files (processed, tagged, moved, a manual run) and act on them.

This document fixes what plugin authors, the editor and the engine depend on: definitions, drafts and revisions, the node contract, values and references, file content inside a run, data on files, connections, branching, execution, idempotency, testing, history, security and limits. The delivery order and the required test coverage are at the end.

## Goals

- **Open-ended.** New capabilities (an AI provider, a crop algorithm, an OCR engine, a notification service) arrive as plugins that add nodes and connection types. Core never needs to know about them.
- **Shape uploads before they land.** A ShareX screenshot can lose its EXIF, be trimmed, be classified, and land in the right folder with tags and attached text. The unprocessed file is never served.
- **Richer data on files.** Typed fields and attachments that are searchable, filterable, private by default and traceable to where they came from.
- **Correct before clever.** Every step is a durable boundary, every internal mutation is idempotent, and every run can be explained after the fact.
- **One contract.** Built-in nodes use the same contract as community nodes, and the same descriptors can later describe nodes served by external workers.

## Non-goals

- A general automation platform. Workflows are about files and the things around them. They never run user-supplied code.
- Code nodes, expression languages, loops and recursion. Values are literals, typed references and logic-free templates.
- Loading plugins at runtime. Nodes and connection types are compiled in (ADR 0010). External workers are a later contract that reuses the same descriptors (PROJECT.md §11).
- Parallel steps inside one run, distributed workers, or anything beyond the single-container default with SQLite.

## Concepts

| Term | Meaning |
| --- | --- |
| Workflow | A named automation owned by one user, of kind `intake` or `library`, enabled or disabled. |
| Draft | The editable definition of a workflow. One per workflow. Never executed except in tests. |
| Revision | An immutable, validated, published copy of a draft. Runs always use the revision they started with. |
| Trigger | The first node. It decides which events start a run and what the run starts with. |
| Node type | A kind of step: a serializable descriptor plus an executor, registered by a plugin, with a major version. |
| Step | One use of a node type in a workflow, with its own id and settings. |
| Port, edge | A named exit of a step, and a link from a port to another step. |
| Run | One execution of a revision for one event. |
| Step run | One step's execution within a run: state, attempts, outputs, error, timing, versions. |
| Subject | The library file a run is about. Fixed when the run starts; see [Subject and targets](#subject-and-targets). |
| Working file | File content in progress inside a run: staged bytes plus a name and detected type. Never in the library and never served. |
| Working attachment | Large text or structured output in progress inside a run, passed by reference. |
| Quarantine | Private holding area for received content whose intake run did not save it. |
| Upload profile | Settings for how uploads from a token or the web app are handled, including which intake workflow applies. |
| Connection | A configured outside service (an AI provider, a Discord webhook) that nodes use through a capability. |
| Field | A typed, user-defined value on a file. |
| Attachment | Named text or structured content stored with a file. |

## Drafts and revisions

- Each workflow has one **draft**: editable, saved as the user works, allowed to be invalid.
- **Publishing** validates the draft and copies it into a new immutable **revision**. Only a published, valid revision can be enabled. Enabling always means "run the latest published revision".
- Runs started before a publish keep their revision. Revisions are never edited, upgraded or rewritten after publishing.
- Tests run the draft (see [Testing](#testing)).
- The editor shows when the draft differs from the published revision, and can discard the draft back to it.

## Definition format

Definitions are canonical JSON. The editor is the normal way to change them; import and export use the same JSON. Existing resources (folders, tags, fields, connections, tokens, workflows) are always referenced by **stable id**, never by name. The editor shows their current names.

This intake workflow strips metadata from every ShareX image, trims it, saves the result as the primary file, and on wide screenshots also keeps the cleaned, untrimmed version:

```json
{
  "schemaVersion": 1,
  "kind": "intake",
  "trigger": {
    "type": "tessra.core.file-received@1",
    "settings": { "mimeTypes": ["image/*"] }
  },
  "steps": [
    { "id": "clean", "type": "tessra.images.strip-metadata@1", "settings": { "content": { "ref": "trigger.content" } } },
    { "id": "trim", "type": "tessra.images.auto-crop@1", "settings": { "content": { "ref": "steps.clean.content" } } },
    {
      "id": "save",
      "type": "tessra.core.save-file@1",
      "settings": {
        "content": { "ref": "steps.trim.content" },
        "primary": true,
        "folder": { "id": "0193a1…", "createPath": "{{ trigger.content.receivedAt | date: 'yyyy-MM' }}" },
        "tags": [{ "id": "0193b2…" }]
      }
    },
    {
      "id": "is-wide",
      "type": "tessra.core.condition@1",
      "settings": { "rules": [{ "value": { "ref": "trigger.content.width" }, "operator": "gte", "operand": 3000 }] }
    },
    {
      "id": "keep-untrimmed",
      "type": "tessra.core.save-file@1",
      "settings": { "content": { "ref": "steps.clean.content" }, "folder": { "id": "0193c3…" } }
    }
  ],
  "edges": [
    { "from": "trigger", "to": "clean" },
    { "from": "clean", "to": "trim" },
    { "from": "trim", "to": "save" },
    { "from": "save", "to": "is-wide" },
    { "from": "is-wide", "port": "true", "to": "keep-untrimmed" }
  ],
  "options": { "maxConcurrentRuns": 4, "onFailure": "quarantine", "history": "standard" }
}
```

- `type` is a node type id and major version, `id@version`, pinned by the revision.
- A step `id` is unique in the workflow, lowercase letters, digits and dashes, and never changes once the step exists. `name` is an optional label.
- The order of `steps` and `edges` in the JSON has no meaning. Dependencies come only from edges.
- An edge without `port` uses the step's only port, `next`.
- `onError` on a step is `fail` (default), `continue` or `route` (see [Errors](#errors)).
- Unknown fields are rejected at the top level and by each node's settings schema.
- The JSON Schema is published at `docs/schemas/workflow-v1.json` when the engine is built. A change that old definitions can't satisfy is a new `schemaVersion` with an explicit upgrade that produces a draft, never a silent rewrite of a revision.

### Validation

Publishing refuses the draft when any of these fail:

- Exactly one trigger of the workflow's kind, every step reachable from it, and no cycles.
- Edges only leave ports the node declares (ports may depend on settings, as with a switch).
- Every node type and major version is registered, its plugin is enabled, and the node is allowed in this kind of workflow and for this owner.
- Settings pass the node's schema. Required inputs are present.
- **References follow the graph.** A reference may point only at the trigger or at an **ancestor**: a step with a path of edges to the referencing step. References to steps on unrelated branches are rejected. A reference to an ancestor that some path can skip ("conditional ancestor") is allowed only where the input is optional or has a default; otherwise the editor asks for a default or a restructure.
- Referenced resources exist, belong to the owner (or are shared with them, for connections) and have the right type.
- Primary Save rules (see [Primary save](#primary-save)).
- Limits: at most 50 steps and 100 edges, definitions at most 256 KiB.

## Values

### Forms

A setting that the node's schema marks as bindable takes one of three forms. Fields that aren't bindable only take literals.

| Form | Example | Meaning |
| --- | --- | --- |
| Literal | `"draft"`, `1920`, `true`, `{ "id": "0193…" }` | The value itself. Resource values are ids. |
| Reference | `{ "ref": "steps.ocr.text" }` | A value from the run, keeping its type. |
| Template | `{ "template": "Shot {{ trigger.file.name }}" }` | A string with placeholders. Only for string inputs. |

Templates are an explicit form, so a literal string containing `{{` is just text.

### Missing, null and empty

These are different values and the engine never confuses them:

| Value | Meaning | Example |
| --- | --- | --- |
| missing | The path doesn't exist in this run | The referenced step was skipped, or a field isn't set on the file |
| `null` | The path exists and has no value | `takenAt` on a screenshot without a capture date |
| `""`, `[]` | An empty string or list | An OCR step that found no text |
| `false`, `0` | Real values | `width` of 0 is a value, not absence |

- A **required** input that resolves to missing or `null` fails the step with `input_missing`, a permanent error naming the reference. It is never silently defaulted.
- An **optional** input that resolves to missing uses the node's default. `null` is passed as `null`.
- Conditions have explicit operators: `exists` (not missing), `is null`, `is empty` (`""` or `[]`), alongside comparisons. Comparisons on missing or `null` values are false; the run log notes which.
- Templates render `null` and missing as an empty string only when the placeholder uses the `default` filter (`{{ steps.ai.topic | default: 'Other' }}`) or the `optional` filter. Otherwise a missing or `null` value in a template fails the step with `input_missing`.

### What a run can read

| Path | Value |
| --- | --- |
| `trigger` | What the trigger produced, frozen at run start: `trigger.content` (intake), `trigger.file` (library), `trigger.processing` (File ready), `trigger.event`. |
| `subject` | The run's subject file as it is now, loaded fresh before each step. Missing in an intake run until the primary file is saved. |
| `steps.<id>` | Outputs of an ancestor step. |
| `run` | `run.id`, `run.startedAt`, `run.workflowId`, `run.test`. |
| `owner` | `owner.id`, `owner.username`. Never email addresses or credentials. |

A **file** value has `id`, `name`, `originalName`, `extension`, `mimeType`, `category`, `size`, `createdAt`, `takenAt`, `width`, `height`, `folder` (`id`, `name`, `path`), `tags` (`id`, `name`), `fields` (by field id, with `key` for display), `attachments` (`id`, `name`, `kind`) and `source` (`web`, `sharex`, `api`, plus `tokenId` and `profileId`). Shares are never readable from a file value.

A **content** value has `id`, `name`, `extension`, `mimeType`, `category`, `size`, `sha256`, `width`, `height`, `takenAt`, `receivedAt` and `source`. Its bytes are reachable only by nodes, through the content API.

### Types

`string`, `number`, `boolean`, `datetime` (UTC), `duration` (ISO 8601), `string[]`, `object` (bounded JSON), and resource types passed as ids: `content`, `attachment` (a working attachment), `file`, `folder`, `tag`, `field`, `connection`. Core loads a resource when a step needs it and checks ownership on every load, so a stale or foreign id never leaks data.

### Templates

A template is text with `{{ path | filter: arg }}` placeholders and no logic. Filters: `date: 'format'` (invariant culture, UTC unless the workflow sets a time zone), `lower`, `upper`, `slug`, `truncate: n`, `replace: 'a', 'b'`, `default: 'text'`, `optional`, `size`, `join: ', '`. Output is at most 4 KiB. Rendered text is data: a rendered folder path is checked by folder name rules, a rendered URL by outbound HTTP rules.

## Subject and targets

- **The subject is fixed when the run starts and never changes.** In a library run it's the trigger's file. In an intake run it's the reserved primary file (see below), which is `Pending` until the primary Save commits it.
- Saving secondary files never changes the subject.
- Every node that changes a library file has a `target` input, a `file` reference that defaults to `{ "ref": "subject" }`. To tag a secondary file, set `target` to `{ "ref": "steps.keep-untrimmed.file" }`.
- A step whose target is the pending primary file before it's saved fails with `target_pending`. Validation flags this when the primary Save isn't an ancestor of the step.

## Intake workflows

### Upload profiles

Upload profiles decide which uploads go through which intake workflow. Profiles are planned as B08 in the 0.2 backlog; workflows need only these settings from them:

| Setting | Values | Default |
| --- | --- | --- |
| Intake | `automatic` (first matching enabled intake workflow, in the user's order), a specific workflow id, or `bypass` (never run intake) | `automatic` |
| Wait for primary save | 0 to 60 seconds | 0 |

- Every API token has a profile; the web app uses the user's default profile. Until profiles exist, each token and the web app behave as the default profile.
- An explicitly assigned workflow runs even if its trigger filters don't match; a disabled assigned workflow means the upload commits normally and the run history notes it.
- `bypass` commits uploads exactly as today.

### From upload to run

1. The upload is streamed to staging, its type detected and hashed, as today.
2. Tessra resolves the intake workflow from the profile. With none, the upload commits as today.
3. In one transaction: reserve the **primary file** (a `Pending` file with its final id, deletion token and, when requested, share token), create the run with the staged upload as its first working file and the reserved file as its subject, and queue the trigger's step job.
4. Respond. With a profile wait of 0, respond at once. Otherwise wait up to the profile's limit for the primary Save to commit, then respond either way. The response always has the same shape and the same **stable reserved links**; a `state` field says `active` or `pending`.

### Pending, saved, quarantined

- **The reserved id and links never change.** Whatever happens, they either serve the content the primary Save committed or answer `404`.
- While `Pending`: the share page shows "processing" and refreshes; raw and direct links wait up to 20 seconds, then answer `503` with `Retry-After`; the library shows the file with a processing badge linked to the run.
- **Never served:** the unprocessed upload, working files and quarantined content are never reachable through file links, share links or the library.

### Primary save

- A Save step with `primary: true` commits content into the reserved primary file instead of creating a new file.
- **Several primary Saves may exist on mutually exclusive paths:** different ports of the same condition or switch, with no path from one primary Save to another. Validation rejects a definition where two primary Saves could both run in one run.
- At runtime the reservation is claimed with a conditional update (`Pending` → `Active`, guarded by run id). Only one primary Save can commit per run; any other gets `primary_already_saved` and fails permanently. This guards against a validation gap, not normal behavior.

### When intake doesn't save the primary file

If an intake run reaches a final state without committing the primary file (a step failed, the run was canceled, a branch had no primary Save), the workflow's `onFailure` applies:

| Policy | Effect |
| --- | --- |
| `quarantine` (default) | The received content moves to private quarantine. The reserved links answer `404`. The run is recoverable. |
| `discard` | The received content is deleted. The reserved links answer `404` for good. |
| `save-received` | The received content is saved unchanged as the primary file. **Must be chosen explicitly**; the editor warns that unprocessed content (EXIF and all) will be stored and served. |

### Quarantine

- Quarantined content stays on the server's disk under the data directory, outside the library and storage provider, visible only to its owner under Automations > Quarantine and on the run page.
- From there the owner can **retry the run** (same revision, from the failed step, reusing working files while they exist), **re-run** it with the current revision, **release** the received content as the primary file (the stable links start working), download it, or **delete** it.
- Quarantine counts toward the global staging limit and is deleted after the quarantine retention period, at which point the reserved file is released and its links stay `404`.
- Backups do not include quarantine; the docs say so.

### Working files

- A working file is staged bytes plus a name and detected type, under the data directory's temp folder.
- Content nodes take a `content` value and return a new one; they never change their input, so branches can share a working file.
- Each new working file's type is detected from its bytes.
- Per-run limits: at most 10 working files and 4 times the received size in total. A global staging limit covers all runs (see [Limits](#concurrency-and-limits)).

### Save file

Settings: `content`, `name` (template; extension kept by default), `folder` (an id, optionally with `createPath` to create subfolders under that folder), `tags` (ids, or names with `create: true`), `fields`, `attachments`, `share` (with expiry), `primary`. Outputs: `file`, and `shareUrl` when a link was made.

- Saving uses the upload commit: blob stored, checksum verified, `file.uploaded` written with the run's origin, processors queued.
- Save is idempotent by operation key (see [Operation idempotency](#operation-idempotency)).

## Library workflows

A library workflow's subject is the file in its trigger event (or the file the user ran it on). Library workflows can also work with content: Load content turns a file into a working file, content nodes transform it, and Save file stores the result as a new file next to the original. Replacing a saved file's content in place needs file versions and comes later.

## Triggers

| Trigger | Kind | Starts a run when | Trigger data |
| --- | --- | --- | --- |
| File received | intake | An upload resolves to this workflow (see above) | `content`, `source` |
| Manual | library | The user runs it on files from Files, the inspector or Ctrl+K | `file` |
| File ready | library | A saved file's processing reaches a final state, or 2 minutes pass | `file`, `processing` |
| File uploaded | library | A file is saved, before processing | `file` |
| Tag added | library | A tag is added to a file | `file`, `tag` |
| Field changed | library | A field value is set or changed | `file`, `field`, `previous` |
| Moved into folder | library | A file is moved into a folder | `file`, `folder`, `previousFolder` |
| Schedule | library | Later stage (see [Delivery](#delivery)) | |
| Webhook | library | Later stage | |

- **File ready reports how processing went.** `trigger.processing.status` is `succeeded` (every processor succeeded), `partial` (some failed), `failed` (all failed), `timed_out` (still running after 2 minutes) or `none` (no processor accepted the file), with `processors[]` giving each processor's id, version and status. Workflows that need dimensions should check it. It needs a new `file.processed` event.
- Trigger filters reference resources by id (folders, tags, fields, tokens).
- Events gain `source`, `tokenId` and `profileId` on uploads, and `origin` on every event a workflow causes (see [Loops](#loops)).

## Data on files

### Fields

- Users define fields under Settings > Fields: stable id, key, label, and type (text, long text, number, date, yes/no, choice, list of text, link). Renaming a key or label never breaks workflows, which use the id.
- Plugins can declare fields their nodes write; the user adds them with one click.
- Values are shown and edited in the inspector, filter the Files page (`field.<id>=…` in the URL), and are readable in workflows as `subject.fields.<id>`.
- Setting a value writes `file.field-changed`.

### Attachments

- Named content on a file: kind `text`, `markdown` or `json`, up to 1 MiB, stored as a blob. Text and Markdown are indexed with SQLite FTS5 for search.
- Attachments follow the file: same owner checks, trashed, restored and deleted with it, included in backups.
- The inspector lists them with copy and download.

### Working attachments

Nodes that produce large text or structured output (OCR of a long page, an AI extraction) return a **working attachment**: a typed reference (`attachment`, with kind, content type and size) to content staged with the run. Step outputs stay small. Save file or Add attachment persists it onto a file; otherwise it's deleted with the run's working files. A node reads one through the content API.

### Privacy and provenance

- **Private by default.** Share pages and share-link APIs never expose fields or attachments. A field can be marked "show on share pages"; attachments can't, until there's a reason.
- **Provenance.** Every field value and attachment records where it came from: `user`, `api` (token id), or `workflow` (workflow id, revision, run id, step id, node type and version, plugin release), and when. The inspector shows it ("Set by Sort screenshots, run 12 Nov, 14:02").
- Values written by workflows are not trusted more than user input: they're validated by field type and length like any other write.

## Connections

A connection is an outside service, set up once and used by any number of workflows.

- **Plugins add connection types.** A type has an id, a serializable descriptor (settings schema with secret fields marked, capabilities provided) and an implementation (the client, and a "Test connection" check).
- **Nodes ask for a capability, not a type.** `ai.chat` (messages in, text or schema-constrained JSON out, optional images) lets an AI classify node use OpenAI-compatible endpoints (which cover Ollama), Anthropic or a community provider. Capabilities start small (`ai.chat`, `notify`, `http`) and grow as plugins need them.
- **Secrets** are encrypted with ASP.NET Data Protection keys in the data directory (backed up with it), never shown after saving, decrypted only for the step using them, never stored in run records, and redacted from logs, errors and outputs.
- **Scope.** Connections belong to a user. Administrators can create shared connections (a house Ollama server) and choose which users may use them; users never see their secrets. A connection can also be limited to specific workflows.
- **Usage limits** per connection: requests per minute, concurrent requests, and an optional daily cap on requests. AI connections may add a daily token cap. A step that hits a limit waits (state `retrying`) rather than failing, until its run lifetime runs out.
- **Dependencies are tracked.** Publishing records which connections each revision uses. Deleting a connection that an enabled workflow's published revision uses is refused with the list of workflows; disabling them first allows it. Runs already in progress fail the affected step with `connection_unavailable`.
- **Changes apply to future steps.** Each connection has a revision number; step runs record the connection id and revision they used. Editing a connection doesn't affect steps already finished.
- **What leaves the server is visible.** A connection states its endpoint and whether it is local. Nodes that send file content or text out say so in the editor.
- Exports replace connections with placeholders; an import opens as a draft listing the connections, nodes and resources it needs.

## Nodes

### Kinds and declarations

| Kind | Does | Examples |
| --- | --- | --- |
| `trigger` | Starts runs | File received, manual, file ready |
| `condition` | Picks the next port | Condition, switch |
| `transform` | Computes values | Set values, AI classify, OCR |
| `content` | Makes a new working file | Strip metadata, crop, convert |
| `action` | Changes Tessra or the outside world | Save file, tag, move, share, webhook |
| `control` | Changes how the run proceeds | Wait, stop |

Every node also declares:

- **Effects:** `none`, `internal` (changes Tessra through core services) or `external` (talks to the network).
- **Retry safety:** `safe` (repeating has no further effect: pure nodes and all core actions), `keyed` (an external effect that the receiver can deduplicate with the idempotency key), or `unsafe` (an external effect that may happen twice). Unsafe nodes run with one attempt unless the user raises it, and the editor and run page say "may run twice if retried".
- **Resource class:** `light`, `cpu`, `io`, `external` or `ai`, for concurrency limits.
- **Workflow kinds** it may be used in, whether it is for administrators only, timeout (default 2 minutes, at most 10), and the fields it may write.

### Descriptor and executor

A node type is two parts, kept separate:

- **Descriptor:** serializable data. Id, major version, kind, effects, retry safety, resource class, name, description, Lucide icon name, settings schema, outputs with types, ports (fixed, or a rule such as "one per switch case plus `default`"), capabilities required, workflow kinds, limits. Descriptors are served to the editor and validated without creating an executor, and are the same shape an external worker will publish later.
- **Executor:** the implementation, resolved per step from a fresh dependency injection scope.

```csharp
public void Configure(ITessraPluginBuilder plugin)
{
    plugin.AddNode<RenameDescriptor, RenameExecutor>();
}

public sealed class RenameDescriptor : NodeDescriptor<RenameDescriptor.Settings>
{
    public sealed record Settings(
        [property: Bindable, Required, MaxLength(255)] string Name,
        [property: Bindable] FileRef? Target,
        bool KeepExtension = true);

    public override string Id => "tessra.core.rename";
    public override int Version => 1;
    public override NodeKind Kind => NodeKind.Action;
    public override NodeEffects Effects => NodeEffects.Internal;
    public override RetrySafety RetrySafety => RetrySafety.Safe;
    public override string Name => "Rename";
    public override string Icon => "i-lucide-pencil";
    public override IReadOnlyList<NodeOutput> Outputs => [new("name", ValueType.String)];
}

public sealed class RenameExecutor : INodeExecutor<RenameDescriptor.Settings>
{
    public async Task<NodeResult> ExecuteAsync(NodeContext<RenameDescriptor.Settings> step, CancellationToken ct)
    {
        var target = step.Settings.Target ?? step.Subject;
        var file = await step.Files.RenameAsync(target, step.Settings.Name, step.Settings.KeepExtension, ct);
        return NodeResult.Next(new { name = file.Name });
    }
}
```

`NodeDescriptor<TSettings>` generates the JSON Schema from the settings record and its attributes (labels, help, enums, ranges, lengths, `Required`, `Bindable`, `Multiline`, and pickers for folders, tags, fields, tokens and connections by capability). Only a documented subset of JSON Schema is supported, so every schema renders as a form.

### Versions

- **Node major version** (`Version`): raised when settings, outputs or ports change incompatibly. Compatible additions keep it.
- **Plugin release version:** every plugin reports a semantic version (from its assembly's informational version). Step runs record the plugin id, plugin release, node id and node major version that actually ran.
- **No silent upgrades.** A revision runs only with the node major version it pinned. If that version is no longer registered, the step fails with `node_version_unavailable` and the workflow is marked "needs update". A plugin may provide `UpgradeSettings(fromVersion, settings)`; the editor uses it to produce an upgraded **draft**, which the user reviews and publishes.
- A plugin can keep registering an old major version alongside the new one to keep old revisions running.

### What Tessra gives an executor

`NodeContext<TSettings>`:

- `RunId`, `StepId`, `Attempt`, `IdempotencyKey` (`{runId}:{stepId}`, the same on every attempt), `DryRun`, `OwnerId`, `Deadline`, `Settings` (resolved).
- `Subject`: the run's subject reference.
- `Content`: opens `content` and `attachment` values as streams; creates working files and working attachments, enforcing limits.
- `Files`: the library API, scoped to the owner. Reads files, fields and attachments; performs core actions (save, tag, untag, set field, attach, move, create folder path, rename, share, trash). Each action checks ownership and state, is idempotent by operation key, takes the target file's mutation lock, and writes events with the run's origin. In tests it reads and writes the test workspace instead.
- `Connections`: resolves a connection by capability after checking scope and usage limits.
- `Http()`: an `HttpClient` that enforces the outbound rules.
- `Log(message)`: up to 8 KiB per step.
- `Services`: the job's scope.

Executors return `NodeResult.Next(outputs)`, `NodeResult.Port(name, outputs)`, `NodeResult.Wait(until, outputs)` or `NodeResult.Stop(reason)`. Outputs are checked against the descriptor and limited to 64 KiB; larger results go in working attachments. Failures throw `NodeException(code, message, retryable)`; any other exception is retryable. Content executors must protect themselves against hostile input like file processors do.

### Built-in nodes

Core nodes are in a `tessra.core` plugin, image nodes extend `tessra.images`, and Discord, HTTP and AI are separate plugins so they read as community-style examples. Stages refer to [Delivery](#delivery).

| Node | Kind | Settings → outputs | Stage |
| --- | --- | --- | --- |
| Manual, file ready, file uploaded, tag added, field changed, moved into folder | trigger | Filters → `file` | 1 |
| Condition | condition | Rules (`all`/`any`, one level of groups) → `true`, `false` | 1 |
| Switch | condition | Value, ordered cases → one port per case, `default` | 1 |
| Set values | transform | Named values → those values | 1 |
| Rename | action | Target, name, keep extension → `name` | 1 |
| Add tags, remove tags | action | Target, tag ids (or names with create) → `tags` | 1 |
| Move to folder | action | Target, folder id, optional `createPath` → `folder` | 1 |
| Create share link | action | Target, expiry → `url`, `expiresAt` | 1 |
| Move to trash | action | Target | 1 |
| Wait | control | Duration or until a time | 1 |
| Stop | control | Reason | 1 |
| File received | trigger | Filters → `content` | 2 |
| Save file | action | See [Save file](#save-file) → `file`, `shareUrl` | 2 |
| Load content | transform | Target → `content` | 2 |
| Strip metadata, auto-crop, resize, convert, compress (`tessra.images`) | content | Content and options → `content` | 2 |
| Set field, add attachment | action | Target, field id or attachment name, value → value | 3 |
| Send webhook (`tessra.http`) | action, keyed | Connection or URL, method, headers, body, include file → `status`, `body` | 3 |
| Post to Discord (`tessra.discord`) | action, unsafe | Connection, content, attach image → `messageId` | 3 |
| AI classify, AI extract (`tessra.ai`) | transform | `ai.chat` connection, content or text, categories or fields → `category`, `confidence`, `description`, values; large text as working attachments | 3 |
| OCR (`tessra.ocr`, sidecar) | transform | Content, language → `text` (working attachment), `confidence` | 3 |

Conditions on types: strings (equals, contains, starts and ends with, glob, regex with the non-backtracking engine and a 50 ms limit), numbers and dates (comparisons, between, older or newer than), lists (contains, any, all), booleans, files and content (MIME type, category, folder, tag, field, attachment), and for all types `exists`, `is null`, `is empty`. String comparisons are case-insensitive unless the rule says otherwise.

## Branching

- **Dependencies come from edges only.** A step's dependencies are its incoming edges; JSON order never matters.
- A finished step **activates** the edges leaving the port it chose and **settles** all its outgoing edges.
- **A step becomes ready when all its incoming edges are settled and at least one is activated.** If all are settled and none is activated, the step is **skipped**, and its outgoing edges are settled without being activated. Skips propagate down the graph this way.
- **Joins:** a step with several incoming edges runs once, after every incoming branch has either reached it or been skipped.
- **One step at a time per run.** When several steps are ready, the next is chosen by topological depth, then by step id, so a run's order never depends on timing or JSON layout.
- A run's steps reach final states when no step is ready, running, retrying or waiting.

## Execution

### From event to run

- **Intake:** inside the upload commit (see [From upload to run](#from-upload-to-run)).
- **Library:** core writes an outbox event in the same transaction as the change. The dispatcher queues a `workflow.dispatch` job for events that have enabled listeners. That job checks each listening workflow's trigger filter and loop rules, then inserts the run and its trigger's step job in one transaction. A unique index on (workflow, event id) makes a repeated dispatch start nothing.
- Disabled workflows, disabled owners and events about trashed or deleted files start nothing.

### One job per step

Every step is exactly one `workflow.step` job, payload `{ runId, stepId }`, dedup key `wf:{runId}:{stepId}`. Steps are not batched into shared jobs; that's a possible optimization once the model is proven, and the contract doesn't depend on it. The handler:

1. Loads the run and revision; stops if the run isn't running.
2. Resolves settings from ancestor outputs; fails with `input_missing` where required values are absent.
3. Checks resource-class, per-node and connection limits; if over, reschedules itself without using an attempt.
4. Runs the executor with the timeout.
5. In one transaction fenced by the job's lease token (ADR 0009): records the step run, applies edge activation and skips, inserts jobs for newly ready steps, and finalizes the run if nothing remains.

### Wait

`NodeResult.Wait(until)` ends the step's job with the step in `waiting` and a continuation job queued with `DueAt = until`. No worker is held while waiting; the continuation survives restarts like any queued job, and when it runs the step completes and the graph moves on. Connection usage limits use the same mechanism.

### States

| Run state | Meaning |
| --- | --- |
| `queued` | Created; no step started yet (or held by the workflow's concurrency limit). |
| `running` | A step is running or ready. |
| `retrying` | No step running; at least one step is waiting for its next attempt. |
| `waiting` | No step running or retrying; at least one step is in a Wait. |
| `succeeded` | Every reached step succeeded. |
| `completed_with_errors` | The run finished, but at least one step failed with `onError: continue` or `route`. |
| `failed` | A step failed with `onError: fail`, or the run hit its lifetime. Intake runs record their `onFailure` outcome (`quarantined`, `discarded`, `saved_received`). |
| `canceled` | Canceled by the user, by disabling with cancel, or because the subject was trashed or deleted. |

Step runs are `pending`, `ready`, `running`, `retrying`, `waiting`, `succeeded`, `failed`, `skipped` or `canceled`.

### Concurrency and limits

| Limit | Default | Setting |
| --- | --- | --- |
| Runs in progress per workflow | 4 (others stay `queued`) | Per workflow |
| Runs in progress per user | 20 | `Tessra:Workflows:MaxRunsPerUser` |
| Steps executed per run | 200 | Fixed |
| Execution lifetime, intake | 1 hour | `Tessra:Workflows:IntakeExecutionLifetime` |
| Execution lifetime, library (including waits) | 30 days | `Tessra:Workflows:LibraryExecutionLifetime` |
| Step timeout | 2 minutes, nodes may declare up to 10 | Per node |
| Step outputs | 64 KiB | Fixed |
| Working files per run | 10, and 4 times the received size | `MaxWorkingFiles`, `MaxWorkingBytesFactor` |
| Global staging (working files, attachments, quarantine, upload sessions) | 10 GiB, and always leave 5% of the disk free | `MaxStagingBytes`, `MinFreeDiskPercent` |
| Resource classes | `light` 8, `cpu` half the cores (at least 1), `io` 4, `external` 4, `ai` 1 | `Tessra:Workflows:Concurrency:{class}` |
| Chain depth | 3 | `MaxChainDepth` |

When global staging is full, new uploads are refused with `507 storage_full` as today; intake never silently bypasses a workflow. Intake step jobs are claimed ahead of library step jobs. Resource-class limits and priorities are new in the job queue (ADR 0009 amendment).

### Simultaneous changes to the same file

Several workflows (and the user) may change the same file at once.

- **Mutation lock per file.** Core actions on a file take a short database lease on that file (`FileLocks`, owner = step job, expires with the job's lease). A step that finds the file locked reschedules itself a few seconds later without using an attempt. Reads never wait.
- **Each action applies to the current state** inside one transaction with the file's `Revision` check, and bumps `Revision`. Additive actions (add tag, set attachment) merge; replacing actions (rename, move, set field) are last-commit-wins, and the event records the previous value so the run log and history show who changed what.
- A step records the file revision it saw and the revision it produced, so the history can show interleaving.
- User edits in the web app use the same revision checks, so a user and a workflow never silently overwrite each other mid-transaction.

### Loops

- Every event caused by a step carries `origin`: workflow id, run id, depth and **ancestry** (the ids of every workflow in the chain that led here).
- A workflow never starts from an event whose ancestry includes itself. This stops direct loops (A → A) and indirect ones (A → B → A).
- Depth is also capped (default 3), and an event at the maximum depth starts nothing. The would-be run is logged on the causing run.
- Files saved by an intake run carry that run's origin, so library workflows they start have depth 1 and the intake workflow in their ancestry.
- Core actions that change nothing write no event.

### Changing workflows during runs

- Publishing creates a new revision; running runs keep theirs.
- Disabling stops new runs; running runs finish unless the user chooses to cancel them. Canceled intake runs apply `onFailure`.
- Deleting a workflow cancels its runs; history stays until retention removes it.
- Deleting a user deletes their workflows, drafts, runs, connections, fields, quarantine and working files.

## Idempotency and retries

### Operation idempotency

Every internal mutation a step makes is an **operation** with a key: `{runId}:{stepId}:{operation}` (for example `…:save`, `…:share`, `…:folder:Screenshots/2026-11`). Core records each operation and its result in a `WorkflowOperations` table **in the same transaction as the mutation**. A repeated attempt finds the record and returns the original result instead of acting again. This makes Save file, Create share link and folder creation exactly-once in effect, not just "check before acting". Records live as long as the run.

### Retries

- Each step retries on its own with its node's retry policy (attempts and backoff, overridable per step, with jitter from the queue). Steps that succeeded never run again within a run.
- Timeouts, network failures, `5xx`, `429` and storage errors retry. Invalid settings, `input_missing`, permission failures, missing resources and other `4xx` responses don't.
- **External side effects.** Keyed nodes send the idempotency key (`Tessra-Delivery: <key>` and `Tessra-Attempt: <n>` on webhooks). If the server dies after an external call succeeded but before the result is recorded, the step runs again: keyed receivers can drop the duplicate; unsafe nodes may duplicate the effect. The docs, editor and run page say so.
- **Retry a failed run:** reruns the failed step and everything after it on the same revision, using stored outputs and working files while they're retained. **Re-run:** a new run on the latest published revision with the same trigger data.

### Errors

Per step, `onError`:

- `fail` (default): the run fails, remaining steps are canceled; intake runs apply `onFailure`.
- `continue`: the step is failed, its outputs are missing (not null), and the run continues through `next`. The run ends `completed_with_errors`.
- `route`: the step gains an `error` port with `steps.<id>.error.code` and `.message`. The run ends `completed_with_errors`.

## Testing

"Test" runs the current **draft**: on a library file for library workflows, on an uploaded or chosen sample file for intake workflows.

- **Test workspace.** A test run gets a private, run-scoped overlay of the owner's library. Internal actions write to the overlay instead of the library: a test rename changes the file's name in the overlay, a test Save creates a virtual file there, a test move changes its folder. Later test steps read through the overlay, so they see the simulated results. Nothing is committed, no events are written, no other workflows start, and the overlay is discarded at the end.
- Content steps run for real on working files, so the editor previews each step's output; working files from tests follow working-file retention.
- External nodes don't call out by default; they return what they would send. The user can tick "Call outside services" for a test, which runs connections for real (they may cost money or post messages) and is labeled as such.
- Test runs appear in history marked as tests.

## Run history

- **Automations page:** intake workflows in priority order, then library workflows, each with trigger, enabled switch, draft status, last run and recent failures. Also Quarantine and Connections.
- **Workflow page:** the canvas and a Runs tab with filters by state.
- **Run page:** the graph with each step's state, chosen port, attempts, timing, versions (node, plugin release, connection revision), resolved settings, outputs, file revisions seen and produced, and log. Retry, Re-run and Cancel; for quarantined intake runs, Release and Delete.
- **Inspector:** a file's runs, including the intake run that saved it, and field and attachment provenance.
- **Operations:** failed workflow steps appear with other failed jobs, linked to their run.

### Retention

These are separate settings with separate defaults:

| What | Default | Setting |
| --- | --- | --- |
| Working files and attachments, after a run succeeds or is canceled | Deleted at once | |
| Working files and attachments, after an intake run fails | Kept for the recovery period | |
| Failed intake recovery period | 14 days | `Tessra:Workflows:IntakeRecoveryPeriod` |
| Quarantine | 14 days | `Tessra:Workflows:QuarantineRetention` |
| Run history, succeeded | 30 days | `SucceededRunRetention` |
| Run history, failed, canceled or completed with errors | 90 days | `FailedRunRetention` |

A recurring job enforces all of them. Pruning a run deletes its step outputs, logs and operation records; files, fields and attachments it created are unaffected.

### Redaction and privacy

- Each workflow chooses how much history to keep: `standard` (states, timing, outputs and logs), `minimal` (states, timing and error codes only; no outputs, settings or logs) or `failures` (outputs and logs only for failed steps).
- Output fields a descriptor marks `Sensitive` (OCR text, AI descriptions, webhook bodies) are stored truncated to 512 characters in history even in `standard`; the full value lives only in working attachments or on the file.
- Secrets are never stored; known secret values are redacted from logs, errors and outputs.
- The owner can delete any run's history. Deleting a file removes its file name and previews from run history (ids remain).
- Administrators see failed workflow jobs in Operations with error codes but not other users' outputs or logs.

## Security

### Trust

Plugins are compiled in and run with the server's trust (ADR 0010). Review is the control, and the contract makes the safe path the easy one:

- Executors reach files, content and connections only through `NodeContext`, which is owner-scoped and enforces the API's checks. Reaching for the database directly is a review failure.
- No user-supplied code, expressions or scripts. Templates have no logic.
- Descriptors are data; forms are generated from schemas. Plugins can't inject HTML, scripts or images into the editor.
- Text from files and models (OCR, AI output) is data. It is never used as a URL, path, credential or share setting without the same checks as user input. AI classification returns one of the user's listed categories or `Other`.

### Access

- Every user can create workflows for their own files; runs act as the owner. Administrators can't see or run other users' workflows.
- Administrator-only nodes run only while the owner is an administrator.
- Every resource reference (file, folder, tag, field, connection, workflow) is checked against the owner at publish and again at execution. A reference that stops being accessible fails the step with `resource_unavailable`.
- Quarantine, working files and test overlays are visible only to their owner.

### Outbound HTTP

`NodeContext.Http()` is the only supported route to the network:

- `http` and `https`, redirects at most 3 times with every hop re-checked.
- Private, loopback, link-local and metadata addresses are refused after DNS resolution (and on each connect, against DNS rebinding), unless an administrator allows them globally (`AllowPrivateNetworks`), by host (`AllowedHosts`), or on a shared connection.
- 10 second timeout (AI connections up to 5 minutes), 1 MiB responses, 256 KiB request bodies unless the node explicitly sends file content, fixed `User-Agent`.
- Sending file content out is an explicit, visible node setting.

### Files

- A saved file's bytes are never changed in place. Content steps make working files; Save makes files.
- Folder paths from `createPath` are created under the chosen folder id only, checked with folder name rules, without `..` or empty segments, at most 8 levels.
- Actions on a trashed or deleted target fail with `resource_unavailable`; a trashed or deleted subject cancels the run.

## Data model

| Table | Columns |
| --- | --- |
| `Workflows` | Id, OwnerId, Kind, Name, Enabled, Priority, PublishedRevisionId, OnFailure, HistoryMode, CreatedAt, UpdatedAt |
| `WorkflowDrafts` | WorkflowId (key), Definition, UpdatedAt |
| `WorkflowRevisions` | Id, WorkflowId, Number, Definition, PublishedAt |
| `WorkflowTriggers` | RevisionId, EventType |
| `WorkflowDependencies` | RevisionId, ResourceType, ResourceId (connections, folders, tags, fields, workflows) |
| `WorkflowRuns` | Id, WorkflowId, RevisionId, OwnerId, EventId, SubjectFileId, State, Outcome, TriggerData, Origin (depth, ancestry), Test, CreatedAt, StartedAt, CompletedAt, ExpiresAt, ErrorCode |
| `WorkflowStepRuns` | RunId, StepId, NodeType, NodeVersion, PluginId, PluginRelease, ConnectionRevisions, State, Port, Attempts, NextAttemptAt, ResumeAt, Outputs, ErrorCode, ErrorMessage, Log, FileRevisions, StartedAt, CompletedAt |
| `WorkflowOperations` | Key (unique), RunId, Result, CreatedAt |
| `WorkingItems` | Id, RunId, StepId, Kind (file or attachment), Path, Name, MimeType, Size, Sha256, Width, Height, CreatedAt |
| `Quarantine` | Id, RunId, OwnerId, ReservedFileId, Path, Name, MimeType, Size, Sha256, CreatedAt, ExpiresAt |
| `FileLocks` | FileId (key), Holder, ExpiresAt |
| `Connections` | Id, OwnerId (null when shared), Type, Name, Settings, Protected, Revision, Limits, AllowPrivateNetwork, CreatedAt, UpdatedAt |
| `ConnectionGrants` | ConnectionId, UserId or WorkflowId |
| `FieldDefinitions` | Id, OwnerId, Key, Label, Type, Options, ShowOnShares, PluginId, CreatedAt |
| `FileFields` | FileId, FieldId, typed value columns, Provenance, UpdatedAt |
| `Attachments` | Id, FileId, Name, Kind, BlobId, Size, Provenance, CreatedAt |

Reserved files use a new `FileState.Pending`, skipped by the library, search, quotas and backups.

API: `/api/v1/workflows` (list, create, get, draft get and save, validate, publish, enable, disable, reorder, duplicate, delete, export, import, test, run on files), `/api/v1/workflow-runs` (get, retry, rerun, cancel, delete history, release and delete quarantine), `/api/v1/workflow-nodes` and `/api/v1/connection-types` (descriptors), `/api/v1/connections` (with test and dependents), `/api/v1/fields`, `/api/v1/files/{id}/fields`, `/api/v1/files/{id}/attachments`.

## Editor

- **A canvas from the start,** built on Vue Flow (MIT; Nuxt UI has no graph canvas): nodes, ports and edges, a node picker grouped by kind and plugin, auto-layout, zoom and fit. No temporary list editor. Panels, forms, menus and dialogs around the canvas are Nuxt UI, with semantic tokens and strings in `en.json`. The canvas has a keyboard-accessible outline view of the same graph for screen readers and small screens.
- **Settings panel** generated from the node's schema.
- **Value picker** for every bindable input, with three modes:
  - *Literal:* the schema's widget (text, number, switch, enum, folder, tag, field or connection picker).
  - *Reference:* a tree of the run's values available at that step, limited to ancestors and filtered to compatible types. Conditional ancestors are marked "may be missing".
  - *Template:* string inputs only; text with placeholders inserted from the same tree, and a live preview against the last test run.
- **Validation inline** on nodes and edges, **draft status** with Publish and Discard, and **Test** with per-step results and content previews.
- Node names and descriptions come from descriptors; built-in nodes also have `en.json` keys, which win when present.

## Delivery

Each stage builds on the same contracts. Later stages add nodes, not new engines.

### Stage 1: engine, contracts and canvas

- Contracts in `Tessra.Plugins`: descriptors and executors, settings attributes, `NodeContext`, results, errors, `AddNode`, plugin release versions.
- Engine: drafts and revisions, validation, dependency rules, values (missing and null semantics), templates, one job per step, branching, joins, skips, Wait continuations, states, operation idempotency, file locks, loops with ancestry, resource classes and limits, retention and redaction.
- Events: `file.processed`, `origin` on workflow-caused events.
- Nodes: library triggers, condition, switch, set values, rename, tags, move, share, trash, wait, stop.
- UI: Automations page, basic canvas with value picker, test workspace, run history, inspector section, manual run from Files.
- **Proof:** a manual library workflow that, when a file is an image wider than 1920 px, renames it and tags it, and otherwise moves it to a folder, passes every engine test in [Required tests](#required-tests).

### Stage 2: intake

- File received, upload profile intake assignment and wait (minimal profiles if B08 hasn't shipped), pending reservations and stable links, working files, Load content, Save file with primary rules, `onFailure`, quarantine and recovery, global staging limits.
- Image content nodes: strip metadata, auto-crop, resize, convert, compress.
- **Proof:** the ShareX example at the top of this document, including crash and quarantine recovery.

### Stage 3: data and outside services

- Fields, attachments, working attachments, FTS5 search, provenance, share privacy.
- Connections with capabilities, scope, limits and dependency tracking; HTTP, Discord and AI (`ai.chat`: OpenAI-compatible and Anthropic) plugins.
- OCR as a sidecar-backed node.
- Import and export, starter templates.
- **Proof:** OCR and AI classification sort screenshots into folders by topic with their text searchable, against a local model.

### Later, on the same contracts

External worker execution (tier 2, serving the same descriptors), schedules and webhooks, human review steps, file versions with Replace content, and the community plugin index.

### Docs

`docs/automations.md` (user guide), this document kept in step with what's built, and `docs/plugins.md` extended with "Writing a node" and "Writing a connection type".

## Required tests

Automated tests, mostly integration tests against SQLite with the job runner driven step by step (as in `ProcessingTests`), cover:

| Area | Cases |
| --- | --- |
| Dispatch | Duplicate event dispatch starts one run; repeated `workflow.dispatch` jobs are no-ops. |
| Crashes and leases | Crash between an external call and recording its result (keyed and unsafe nodes); lease expiry mid-step with a second worker taking over and the first unable to record. |
| Internal effects | Repeated Save file, Create share link and folder creation produce one effect each. |
| Graph | Branch activation and skip propagation; joins of two and three branches; references to missing upstream outputs (required fails, optional defaults); rejected references to unrelated branches. |
| Values | Missing vs `null` vs `""` vs `false` vs `0` in conditions, templates and required inputs. |
| Revisions | Publishing while runs are in progress; a removed node major version fails as `node_version_unavailable` without upgrading. |
| Connections | Deletion blocked by dependents; modification mid-run records the revision used; usage limits reschedule; unauthorized connection references rejected at publish and execution. |
| Concurrency | Two workflows and a user changing the same file at once: locks, revisions and last-commit-wins recorded. |
| Intake | Cancellation before and after the primary save; two primary Saves (rejected at publish, `primary_already_saved` at runtime); failed intake retry and release from quarantine; `discard` and explicit `save-received`; stable reserved links through every outcome; profile wait and bypass. |
| Staging | Working-file retention and cleanup on success, cancel, failure and expiry; global staging limit refusal. |
| Access | Quarantine and working files private to the owner; unauthorized file, folder, tag and field references. |
| Outbound | Private, loopback, link-local and metadata addresses refused, including after redirects and DNS changes; allowlist exceptions. |
| Testing | Dry runs write only to the overlay, downstream steps see simulated state, nothing is committed and no events are written. |
| History | `minimal`, `failures` and sensitive-output truncation; secret redaction; retention pruning. |
| Wait | Restart during a Wait resumes on time without holding a worker. |
| Loops | Direct (A → A) and indirect (A → B → A) loops stopped by ancestry; depth cap. |

## Decisions

Settled 2026-11-30:

1. Branching (a DAG with joins) from schema version 1, replacing PROJECT.md's plan of linear workflows until 0.5.
2. Every user can create workflows for their own files; administrator-only nodes; finer permissions later.
3. File ready is the default library trigger, and reports processing outcome.
4. Vue Flow for the canvas, which ships in the first stage instead of a list editor.
5. Workflow-caused events may start other workflows, bounded by ancestry and depth 3.
6. Intake workflows with working content and Save file; failed intake goes to private quarantine by default, and saving unprocessed content requires an explicit `save-received`.
7. Uploads respond at once with stable reserved links; upload profiles may set a bounded wait.
8. Fields, attachments and connections as described, private on shares by default and with provenance.
9. The architecture review's 28 corrections and its delivery order, as reflected throughout this document.

## Open questions

1. **Replacing content in place.** When file versions and Replace content arrive, should existing share links serve the new content? Proposed: yes, with a per-step option to keep links on the old version.
2. **Private networks.** Proposed: off by default, opened per host or per shared connection.
3. **Name in the UI.** Proposed: "Automations" in the sidebar and pages, "workflow" in the docs and API.
