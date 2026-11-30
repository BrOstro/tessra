# Automation workflows

- **Status:** Draft design for 0.3. Nothing here is built yet.
- **Date:** 2026-11-30
- **Decision record:** [ADR 0012](adr/0012-automation-workflows.md)

A workflow is a trigger followed by a graph of steps. When something happens in Tessra (a file is uploaded, a tag is added, a schedule fires, a webhook is called), every enabled workflow whose trigger matches starts a run. Each step is a node supplied by a plugin, built in or community, and each step runs as its own job on the durable queue (ADR 0009), so a step retries on its own, a broken step never blocks uploads, and every run has a step-by-step history.

This document fixes what plugin authors and the editor will depend on: the definition format, the node contract, the data passed between steps, branching, execution, retries and security limits. Open questions are collected at the end.

## Goals

- Automate the library: sort, tag, rename, share and notify without the user doing it by hand. A ShareX screenshot can land in `Screenshots/2026-11`, get a tag and post its link to Discord.
- Branching from the first release. A condition decides which steps run next.
- One node contract for every step. The built-in nodes use the same contract as community nodes, so the contract is tested by real use before anyone else depends on it.
- Safe to repeat. Delivery is at least once, and nodes are written so a repeat does no harm.
- Diagnosable. A user can see why a run did what it did, which step failed and why, and retry it.

## Non-goals

- A general automation platform. Tessra workflows are about files and the things around them. They are not a replacement for n8n, and they never run user-supplied code.
- Code nodes, expression languages, loops and recursion. Values are references and simple templates (see [Values and templates](#values-and-templates)).
- Loading plugins at runtime. Nodes are compiled in (ADR 0010). External workers are a later, separate contract (PROJECT.md §11).
- Parallel execution inside one run. Branches run one step at a time, in a fixed order. Many runs can still run at once.

## Concepts

| Term | Meaning |
| --- | --- |
| Workflow | A named automation owned by one user, enabled or disabled. |
| Revision | An immutable, validated copy of a workflow's definition. Saving makes a new revision; a run always uses the revision it started with. |
| Trigger | The first node of a workflow. It decides which events start a run and what the run starts with. |
| Node type | A kind of step registered by a plugin, such as `tessra.core.add-tags`, with a version. |
| Step | One use of a node type in a workflow, with its own id and settings. |
| Port | A named exit of a step. Most steps have one (`next`); a condition has `true` and `false`. |
| Edge | A link from a step's port to the next step. |
| Run | One execution of a revision for one event. |
| Step run | One step's execution within a run: state, attempts, outputs, error, timing. |
| Subject | The file a run is about. Most runs have one; webhook and plain schedule runs may have none. |

## Definition format

Definitions are stored as canonical JSON. The editor is the normal way to change them; import and export use the same JSON.

```json
{
  "schemaVersion": 1,
  "trigger": {
    "type": "tessra.core.file-ready@1",
    "settings": { "sources": ["sharex"], "mimeTypes": ["image/*"] }
  },
  "steps": [
    {
      "id": "is-wide",
      "type": "tessra.core.condition@1",
      "name": "Wide screenshot?",
      "settings": {
        "match": "all",
        "rules": [{ "value": { "ref": "file.width" }, "operator": "gte", "operand": 1920 }]
      }
    },
    {
      "id": "move",
      "type": "tessra.core.move-to-folder@1",
      "settings": {
        "path": "Screenshots/{{ file.createdAt | date: 'yyyy-MM' }}",
        "createMissing": true
      }
    },
    {
      "id": "tag",
      "type": "tessra.core.add-tags@1",
      "settings": { "tags": ["screenshot"] }
    },
    {
      "id": "share",
      "type": "tessra.core.create-share@1",
      "settings": { "expiresIn": "P7D" }
    },
    {
      "id": "notify",
      "type": "tessra.discord.post@1",
      "settings": {
        "webhook": { "secret": "0193…" },
        "content": "New screenshot: {{ steps.share.url }}"
      },
      "onError": "continue"
    }
  ],
  "edges": [
    { "from": "trigger", "to": "is-wide" },
    { "from": "is-wide", "port": "true", "to": "move" },
    { "from": "is-wide", "port": "false", "to": "tag" },
    { "from": "move", "to": "tag" },
    { "from": "tag", "to": "share" },
    { "from": "share", "to": "notify" }
  ],
  "options": { "maxConcurrentRuns": 4 }
}
```

- `type` is a node type id and a major version, `id@version`. A revision pins the version it was saved with.
- A step `id` is unique in the workflow, lowercase letters, digits and dashes. It never changes once a step exists, because run history and references use it. `name` is the label shown in the editor.
- An edge without `port` uses the step's only port, `next`.
- `onError` is `fail` (the default), `continue` or `route` (see [Errors](#errors)).
- Unknown top-level fields are rejected. Unknown fields inside `settings` are rejected by the node's schema.
- The JSON Schema for this format is published at `docs/schemas/workflow-v1.json` when stage 1 is built. A change that old definitions can't satisfy is a new `schemaVersion` with an automatic upgrade.

### Validation

Saving runs every check below and refuses the revision when one fails. A workflow can be saved as a disabled draft with problems, but only a valid revision can be enabled.

- Exactly one trigger, and every step reachable from it.
- No cycles. Edges only point to steps; no edge leaves a port the node doesn't declare.
- Every node type and version is registered and its plugin is enabled.
- Settings pass the node's schema. References point to values that exist and have a compatible type.
- A reference to a step that is not on every path to the referencing step is allowed but flagged in the editor: the value is empty when that step was skipped.
- Limits: at most 50 steps and 100 edges, definitions at most 256 KiB.
- The owner may use every node in it (some nodes are for administrators only).

## Values and templates

Settings are where values come from. A setting that the node's schema marks as bindable takes one of three forms:

| Form | Example | Meaning |
| --- | --- | --- |
| Literal | `"screenshot"`, `1920`, `true` | The value itself. |
| Reference | `{ "ref": "steps.ocr.text" }` | A value from the run, keeping its type. |
| Template | `"Shots/{{ file.createdAt \| date: 'yyyy' }}"` | A string with placeholders. Any string containing `{{` is a template. |

Secrets are a fourth form, `{ "secret": "<id>" }`, allowed only where the schema marks a field as a secret (see [Secrets](#secrets)).

### What a run can read

| Path | Value |
| --- | --- |
| `file` | The subject as it is now, loaded fresh before each step. After a rename step, `file.name` is the new name. |
| `trigger` | What the trigger produced, frozen when the run started. `trigger.file` is the subject as it was then. |
| `steps.<id>` | The outputs of an earlier step. Empty when the step was skipped or has not run. |
| `run` | `run.id`, `run.startedAt`, `run.workflowName`, `run.test`. |
| `owner` | `owner.id`, `owner.username`. Never email addresses or credentials. |

A file value has `id`, `name`, `originalName`, `extension`, `mimeType`, `category` (image, video, text and so on, as the library shows), `size`, `createdAt`, `takenAt`, `width`, `height`, `folder` (`id`, `name`, `path`), `tags` (names) and `source` (`web`, `sharex`, `api`, plus `tokenName` for token uploads). Shares are never readable from `file`; a step that creates a share outputs its URL.

### Types

`string`, `number`, `boolean`, `datetime` (UTC), `duration` (ISO 8601), `string[]`, `file`, `folder`, `object` (JSON, bounded). A `file` or `folder` value is passed between steps as an id and loaded by core when a step needs it, so a stale or other user's id never leaks data: core checks ownership on load.

### Templates

A template is text with `{{ path | filter: arg }}` placeholders. There is no logic, no loops and no function calls; the only operations are these filters:

`date: 'format'` (.NET custom format, invariant culture, UTC unless `tz` is set on the workflow), `lower`, `upper`, `slug`, `truncate: n`, `replace: 'a', 'b'`, `default: 'text'`, `size` (human-readable bytes), `join: ', '`.

A missing value renders as an empty string and the run log notes it. Templates render to at most 4 KiB. Rendered text is data: a template that renders a folder path is still checked by the folder name rules, and one that renders a URL is still checked by the outbound HTTP rules.

## Triggers

A trigger is a node with kind `trigger`. It names the events it listens to, filters them, and turns a matching event into the run's subject and `trigger` values. Plugins can add triggers for their own events.

| Trigger | Starts a run when | Settings |
| --- | --- | --- |
| File ready | A file is uploaded and its processors have finished, or 2 minutes have passed | Sources (web, ShareX, API, specific tokens), MIME types (`image/*`), size range, folder (and subfolders) |
| File uploaded | A file is uploaded, before processors run | Same filters; `width`, `height` and `takenAt` may be empty |
| Tag added | A tag is added to a file | Tags, folder |
| File moved into folder | A file is moved into a folder | Folder, include subfolders |
| Manual | The user runs the workflow on files from the Files page, the inspector or Ctrl+K | Optional MIME filter that limits where it is offered |
| Schedule | An interval or a daily or weekly time passes | Interval or time and days, time zone; optionally a file query (see below) |
| Webhook | A `POST` arrives at the workflow's secret URL | None; the URL is shown once and can be regenerated |

- **File ready is the default** for new workflows, because conditions on size, dimensions or date taken need processors to have finished. It needs a new `file.processed` event, written when the last processor for a file reaches a final state.
- **One run per file.** A schedule trigger with a file query ("files in Inbox older than 30 days", "files tagged `temp`") starts one run for each matching file, at most 1,000 per firing; the rest wait for the next one. A schedule without a query starts one run with no subject.
- **Webhook** requests need the secret in the URL path, are limited to 64 KiB of JSON and 60 requests a minute per workflow, and the JSON becomes `trigger.body`. They never carry a file in stage 1.
- **Events need more context than they carry today.** Upload events gain `source` and `tokenId`; every event written by a workflow step gains `origin` (`workflowId`, `runId`, `depth`). See [Loops](#loops).

## Nodes

### Kinds

| Kind | Does | Effects | Examples |
| --- | --- | --- | --- |
| `trigger` | Starts runs | None | File ready, schedule, webhook |
| `condition` | Picks the next port | None | Condition, switch |
| `transform` | Computes values | None | Set values, format text, parse JSON |
| `action` | Changes Tessra or the outside world | Internal or external | Add tags, move, share, webhook, Discord |
| `control` | Changes how the run proceeds | None | Wait, stop |

`Effects` is declared by the node and drives retries, test mode and limits: `none` (pure, safe to run any number of times), `internal` (changes Tessra through core services), `external` (talks to the network).

### Contract

The contracts go in `Tessra.Plugins` beside jobs and processors. Plugins register nodes in `Configure`:

```csharp
public void Configure(ITessraPluginBuilder plugin)
{
    plugin.AddNode<PostToDiscordNode>();
}
```

```csharp
public sealed class PostToDiscordNode : WorkflowNode<PostToDiscordNode.Settings>
{
    public sealed record Settings(
        [property: Secret] string Webhook,
        [property: Bindable, Multiline, MaxLength(2000)] string Content);

    public override string Id => "tessra.discord.post";
    public override int Version => 1;

    public override NodeDescriptor Describe() => new()
    {
        Kind = NodeKind.Action,
        Effects = NodeEffects.External,
        Name = "Post to Discord",
        Description = "Sends a message to a Discord channel webhook.",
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
        var http = step.Http();
        using var response = await http.PostAsJsonAsync(step.Settings.Webhook + "?wait=true",
            new { content = step.Settings.Content }, ct);
        ...
        return NodeResult.Next(new { messageId = id });
    }
}
```

What a node supplies:

- **`Id`**: lowercase and dot-separated, starting with the plugin id (ADR 0010). Never reused for something else.
- **`Version`**: the major version. Raise it when settings, outputs or ports change in a way old definitions can't use. Changes that keep old definitions working (a new optional setting, a new output) keep the version.
- **`Describe()`**: kind, effects, name, description, icon (a Lucide icon name; nodes can't supply images or HTML), outputs with types, ports, retry policy, timeout (default 2 minutes, at most 10) and whether the node is for administrators only.
- **Settings**: a record. Tessra generates the JSON Schema and the editor form from it, using attributes for labels, help text, enums, ranges, lengths, `Bindable`, `Secret`, `Multiline` and pickers (`FolderPicker`, `TagPicker`, `TokenPicker`). Only a documented subset of JSON Schema is supported, so every schema has a form.
- **Ports**: fixed, or derived from settings for a switch (`NodeDescriptor.PortsFor(settings)`, one port per case plus `default`).
- **`ExecuteAsync`**: receives resolved settings (references and templates already replaced, secrets decrypted) and returns a `NodeResult`.
- **`UpgradeSettings(fromVersion, JsonObject)`** (optional): turns settings saved with an older major version into current ones, so older revisions keep running. A node that drops an old version without an upgrade marks those workflows as needing attention instead of failing silently.

What Tessra gives a node in `NodeContext`:

- `RunId`, `StepId`, `Attempt`, `IdempotencyKey` (`{runId}:{stepId}`, the same on every attempt), `DryRun`, `OwnerId`, `Deadline`.
- `Subject`: the current file, or null.
- `Files`: the workflow file API, scoped to the owner. It reads files and their content as streams, and performs core actions (tag, untag, move, create folder path, rename, share, trash). It checks ownership and state on every call, emits events with the run's `origin`, and makes each action a no-op when it is already done.
- `Http()`: an `HttpClient` that enforces the outbound rules (see [Security](#security)).
- `Log(message)`: a line in the step's run log, at most 8 KiB per step.
- `Services`: the job's scope, for the plugin's own services.

What a node returns:

- `NodeResult.Next(outputs)` or `NodeResult.Port("true", outputs)`.
- `NodeResult.Wait(until, outputs)`: the run continues at that time, used by Wait and by nodes polling a slow external job.
- `NodeResult.Stop(reason)`: the run ends as succeeded, remaining steps skipped.
- Outputs are serialized to JSON, checked against the declared outputs and limited to 64 KiB per step. Larger results, such as OCR text, are stored as artifacts: blobs linked to the subject file with its access rules and lifecycle, the same way as derivatives, and passed as a reference.

Failures: throw `NodeException(code, message, retryable)`. Any other exception counts as retryable. Error messages are stored and shown, so they must not contain secrets; Tessra also redacts known secret values from them.

### Built-in nodes, stage 1

All in a `Tessra.Plugins.Core` plugin (`tessra.core`), plus Discord as its own small plugin so it reads as a community-style example.

| Node | Kind | Settings → outputs |
| --- | --- | --- |
| File ready, file uploaded, tag added, moved into folder, manual | trigger | Filters above → `file` |
| Condition | condition | Rules → ports `true`, `false` |
| Switch | condition | Value, ordered cases → one port per case, `default` |
| Set values | transform | Named values → those values |
| Add tags / remove tags | action, internal | Tags (create missing) → `tags` |
| Move to folder | action, internal | Folder, or a path template with create missing → `folder` |
| Rename | action, internal | Name template, keep extension → `name` |
| Create share link | action, internal | Expiry → `url`, `expiresAt` |
| Move to trash | action, internal | None |
| Wait | control | Duration or until a time → none |
| Stop | control | Reason → none |
| Send webhook | action, external | URL, method, headers (secrets allowed), JSON body template → `status`, `body` (first 16 KiB, parsed when JSON) |
| Post to Discord | action, external | Webhook secret, content → `messageId` |

### Community and later nodes

OCR, AI classification, image transforms and storage routing are planned as nodes in their own plugins (PROJECT.md §10 and §12). Heavy or native work stays out of the main image: those nodes call a sidecar worker, and the node itself is still a compiled-in C# class. A node descriptor is plain data, so the same descriptor can later describe a node served by an external worker over the tier 2 protocol without changing the editor or the engine.

## Branching

- A run starts at the trigger. Each step, when it finishes, activates the edges leaving the port it chose. A condition activates `true` or `false`; an action activates `next`.
- **A step runs once all its incoming edges are settled and at least one was activated.** An edge is settled when its source step has finished (activated or not) or was skipped. A step with every incoming edge settled and none activated is skipped, and its outgoing edges are settled without being activated. This is what lets branches join again: in the example, `tag` runs after `move` on the wide path and straight after the condition on the other.
- **One step at a time.** When several steps are ready, they run in a fixed order: by depth from the trigger, then by their position in `steps`. A run's result never depends on timing.
- A run ends when no step is ready or running.

### Conditions

A condition is a list of rules joined by `all` or `any`, and rules can be grouped one level deep. A rule is a value (usually a reference), an operator and an operand.

| Type | Operators |
| --- | --- |
| string | equals, not equals, contains, starts with, ends with, matches glob, matches regex, is empty |
| number, datetime | equals, greater than, less than, between, is empty; datetimes also "older than" and "newer than" a duration |
| string[] | contains, contains any, contains all, is empty |
| boolean | is true, is false |
| file | MIME type matches, category is, in folder (and subfolders), has tag |

Comparisons on strings are case-insensitive unless the rule says otherwise. An empty value fails every rule except "is empty" and "not equals". Regular expressions use .NET's non-backtracking engine with a 50 ms limit.

## Execution

### From event to run

1. Core writes an outbox event in the same transaction as the change, as today.
2. The dispatcher queues one `workflow.dispatch` job per event type that has an enabled workflow listening.
3. That job loads the enabled workflows whose trigger listens to the event, runs each trigger's filter, and for every match inserts a `WorkflowRun` and the job for its first step in one transaction. A unique index on (workflow, event) means a repeated dispatch starts nothing new.
4. Disabled workflows, workflows of disabled users and events about trashed or deleted files start nothing.

### Steps as jobs

Every step that runs is one `workflow.step` job, payload `{ runId, stepId }`, dedup key `wf:{runId}:{stepId}`. The handler:

1. Loads the run, the revision and the outputs of earlier steps, and stops if the run is no longer running.
2. Resolves the step's settings, loads the subject, checks the subject still exists and is active.
3. Calls the node with a timeout. Pure steps (conditions, transforms) that follow are run in the same job, so a branch costs no extra queue round trip; any step with effects, and any Wait, gets its own job.
4. In one transaction, fenced by the job's lease token (ADR 0009): records the step run, settles edges, inserts jobs for the steps that became ready, and finishes the run if nothing is left.

### States

| Run | Meaning |
| --- | --- |
| `queued` | Created, first step not started. |
| `running` | Has a step running or ready, or is waiting. |
| `succeeded` | Every reached step succeeded or continued past an error. |
| `failed` | A step failed with `onError: fail`. |
| `canceled` | Canceled by the user, or the subject was trashed or deleted mid-run. |

Step runs are `pending`, `running`, `waiting`, `succeeded`, `failed`, `skipped` or `canceled`, and record the node version, chosen port, attempts, outputs, error code and message, log and timing.

### Concurrency and limits

| Limit | Default | Setting |
| --- | --- | --- |
| Runs in progress per workflow | 4 (more wait in `queued`) | Per workflow |
| Runs in progress per user | 20 | `Tessra:Workflows:MaxRunsPerUser` |
| Steps run per run | 200 | Fixed |
| Run lifetime, including waits | 30 days | `Tessra:Workflows:MaxRunLifetime` |
| Step timeout | 2 minutes, node may declare up to 10 | Per node |
| Step outputs | 64 KiB | Fixed |
| Chain depth (see [Loops](#loops)) | 3 | `Tessra:Workflows:MaxChainDepth` |
| Per node type | Declared by the node (for example 1 for local AI) | Per node |

The job queue doesn't yet have per-type limits (ADR 0009); stage 1 adds them for workflow steps.

### Loops

Workflow steps change files, and those changes write events that can start runs. To keep that useful but bounded:

- Every event written by a step carries `origin` with the run's workflow and depth.
- A workflow never starts from an event its own runs caused.
- A run started by a workflow-caused event has depth one more than its cause, and an event at the maximum depth starts nothing. The run log says so.
- Core actions that change nothing (adding a tag that is there) write no event.

### Changing a workflow while it runs

- Saving makes a new revision. Runs already started keep their revision; new runs use the new one.
- Disabling stops new runs. Runs in progress finish unless the user also chooses "Cancel runs in progress".
- Deleting a workflow cancels its runs and keeps their history until history retention removes it.
- Deleting a user deletes their workflows, runs and secrets.

## Retries and safe repeats

- **Each step retries on its own**, with the node's retry policy (attempts and backoff, overridable per step), on top of the queue's backoff with jitter. Steps already succeeded are never run again within a run.
- **Retryable or not.** Timeouts, network failures, `5xx` and `429` responses and storage errors retry. Invalid settings, a missing folder that may not be created, permission failures and `4xx` responses don't.
- **Idempotency key.** Every attempt of a step gets the same `IdempotencyKey`. Core actions are checks before acting (tag present, already in that folder, already named that), so a repeat is a no-op. External nodes send the key: Send webhook adds `Tessra-Delivery: <key>` and `Tessra-Attempt: <n>`, so receivers can drop duplicates.
- **What can still happen twice.** If the process dies after an external call succeeded but before the result is recorded, that step runs again. The docs say so plainly. Internal actions can't double-apply because of the checks above.
- **Retry a failed run** from the run's page: the failed step and everything after it run again on the same revision, using the stored outputs of the steps before. **Run again** starts a new run of the current revision with the same trigger values.

### Errors

Per step, `onError` decides what a failure (after its retries) does:

- `fail` (default): the run fails, remaining steps are canceled.
- `continue`: the step is marked failed, its outputs are empty, and the run carries on through `next`.
- `route`: the step gets an extra `error` port, with `steps.<id>.error.code` and `.message`, for steps that handle the failure (for example, tag the file `needs-review`).

## Test mode

From the editor, "Test on a file" runs the current draft on a chosen file with `run.test = true` and `DryRun` set. Steps with no effects run normally. Steps with effects don't act; they return what they would do ("Would move to Screenshots/2026-11", "Would post: New screenshot: …"), and later steps see plausible outputs. A node that can't describe a dry run reports "Skipped in test" and the test continues with empty outputs. Test runs show in history marked as tests and never start other workflows.

## Run history

- **Automations page:** each workflow with its trigger, enabled switch, last run and recent failure count.
- **Workflow page:** the editor and a Runs tab: newest first, filter by state, each run showing its subject, trigger, duration and result.
- **Run page:** the graph (or the list in stage 1) with each step's state, chosen branch, timing, attempts, settings as resolved (secrets shown as `••••`), outputs and log, with Retry, Run again and Cancel.
- **Inspector:** a file's runs, so "why did this move?" has an answer from the file.
- **Operations:** failed workflow steps show with other failed jobs, linked to the run.
- **Retention:** succeeded runs are kept 30 days, failed and canceled ones 90 days (`Tessra:Workflows:SucceededRunRetention`, `FailedRunRetention`), pruned by a recurring job. Artifacts follow the file, not the run.

## Security

### Trust

Nodes are compiled into the server and run with its full trust (ADR 0010). The controls are review before a plugin is added, and a contract that makes the safe path the easy one:

- Nodes reach files through `NodeContext.Files`, which is scoped to the run's owner and enforces the same checks as the API. A node that reaches for the database directly is a review failure.
- No node evaluates user-supplied code, expressions or scripts. Templates are the only text processing, and they have no logic.
- Node descriptors are data. Settings forms are generated from schemas; nodes can't inject HTML, scripts or images into the editor.

### Who can do what

- Every user can create workflows, which act only on their own files and run as them. Administrators can't see or run other users' workflows, the same as with files.
- Nodes can be marked administrator-only (for example, outbound HTTP to private networks, or storage routing). Workflows using them only run while their owner is an administrator.
- Tokens: a workflow can be run manually or tested only from a signed-in session. API tokens gain a `workflows:run` scope later if a client needs it.

### Secrets

- Stored per user in a `WorkflowSecrets` table, encrypted with ASP.NET Data Protection keys kept in the data directory (and included in backups, so restores keep working).
- Set once, never shown again, replaced or deleted from Settings > Automations > Secrets.
- Referenced from settings by id. Decrypted only for the step that uses them, never stored in run records, and redacted from logs, errors and outputs.
- Exports replace secrets with placeholders. An import opens as a disabled draft that lists the nodes, destinations and secrets it needs, and asks for the secrets before it can be enabled.

### Outbound HTTP

`NodeContext.Http()` is the only supported way for a node to reach the network:

- `http` and `https` only, on any port, with redirects followed at most 3 times and each hop checked again.
- Private, loopback, link-local and metadata addresses are refused after DNS resolution, unless the administrator allows them (`Tessra:Workflows:AllowPrivateNetworks`) or lists allowed hosts (`Tessra:Workflows:AllowedHosts`).
- 10 second timeout, 1 MiB response limit, request bodies limited to 256 KiB, a fixed `User-Agent: Tessra/<version>`.
- Sending file content out (attaching the file to a webhook) is a separate, explicit node setting, shown in the editor as "sends the file to …".

### Files

- A step never changes a file's original bytes. Content-changing work (convert, compress, redact) makes a derivative or a new file.
- Folder paths from templates are split and checked with the folder name rules; `..`, empty segments and paths longer than 8 levels are refused.
- Actions on a trashed or deleted subject cancel the run instead of acting.

## Data model

| Table | Columns |
| --- | --- |
| `Workflows` | Id, OwnerId, Name, Enabled, CurrentRevisionId, CreatedAt, UpdatedAt |
| `WorkflowRevisions` | Id, WorkflowId, Number, Definition (JSON), Valid, CreatedAt |
| `WorkflowTriggers` | WorkflowId, EventType (one row per event the enabled revision listens to, for fast dispatch) |
| `WorkflowRuns` | Id, WorkflowId, RevisionId, OwnerId, EventId (unique with WorkflowId), SubjectFileId, State, TriggerData, Depth, Test, CreatedAt, StartedAt, CompletedAt, ErrorCode |
| `WorkflowStepRuns` | RunId, StepId (unique together), NodeType, NodeVersion, State, Port, Attempts, Outputs, ErrorCode, ErrorMessage, Log, StartedAt, CompletedAt |
| `WorkflowSecrets` | Id, OwnerId, Name, Protected, CreatedAt, UpdatedAt |
| `Artifacts` | Id, FileId, RunId, StepId, Kind, BlobId, ContentType, Size, CreatedAt |

API under `/api/v1/workflows`: list, create, get, save (new revision), validate, enable, disable, duplicate, delete, export, import, test, run on files; `/api/v1/workflows/{id}/runs`, `/api/v1/workflow-runs/{id}` with retry, rerun and cancel; `/api/v1/workflow-nodes` (descriptors and schemas for the editor); `/api/v1/workflow-secrets`. Incoming webhooks at `/hooks/{token}`, outside `/api` so CSRF and session rules don't apply.

## Editor

- **Stage 1, list editor.** Steps are a vertical list of cards in Nuxt UI. A condition card holds a "Yes" and a "No" lane, each a nested list; a switch holds one lane per case. Branches can end or continue below the condition, which covers joins of the common "do this only when" shape. The editor writes the same graph JSON as the canvas will. Workflows with a shape the list can't show (a step joining two unrelated branches) open read-only with a note to use the canvas.
- **Stage 2, canvas.** Drag-and-drop nodes and edges on a canvas, with ports, a minimap, auto-layout and the same settings panel. Nuxt UI has no graph canvas, so this adds a library (Vue Flow, MIT, is the likely choice).
- **Both:** a settings panel generated from the node schema, a value picker that inserts references and template placeholders, inline validation, and "Test on a file".
- Node names and descriptions come from the descriptor. Built-in nodes also have keys in `en.json`, which win when present, so built-ins are translatable from day one; community nodes show their own text.

## Stage plan

### Stage 1: engine and list editor (0.3)

- Contracts in `Tessra.Plugins`: `IWorkflowNode`, `WorkflowNode<T>`, descriptors, settings attributes, `NodeContext`, `NodeResult`, `NodeException`, `AddNode`.
- Events: `file.processed`, `source` and `tokenId` on uploads, `origin` on workflow-caused events.
- Tables, dispatcher, step job, branching, retries, `onError`, loops and limits, per-type concurrency, retention.
- Values, references, templates, conditions, secrets, outbound HTTP rules.
- Built-in nodes in the table above, and Discord as a separate plugin.
- Automations page, list editor, test on a file, run history, inspector section, manual run from Files.
- Docs: a user guide in `docs/automations.md`, this document updated to match what was built, and `docs/plugins.md` extended with a "Writing a node" section.
- Exit: the ShareX screenshot example works end to end; crash, lease-loss, duplicate-dispatch and retry tests pass; a node in a test-only plugin goes through the full contract.

### Stage 2: canvas and more triggers (0.4)

- Canvas editor with joins and auto-layout.
- Schedule trigger with file queries, webhook trigger.
- Import and export, duplicate, starter templates ("Sort screenshots by month", "Clean up Inbox after 30 days", "Post new uploads to Discord").
- Exit: a branching, joining workflow can be built and diagnosed in the canvas by someone who hasn't read this document.

### Stage 3: richer nodes (0.4 and later)

- OCR as a sidecar-backed node, with text as an artifact and in search.
- AI classification with local Ollama-compatible models first, constrained outputs and a review fallback (PROJECT.md §12). Folder routing uses a validated category-to-folder mapping, never a path chosen by the model; unknown categories and low confidence go to a fallback folder or a `needs-review` tag.
- Image transform, storage routing, more notification nodes.
- The external worker protocol (tier 2), with node descriptors served by workers.
- Exit: a contributor adds a node in their own plugin using only `docs/plugins.md`.

## Open questions

1. **Branching from schema version 1.** PROJECT.md planned linear workflows until 0.5. This design has branching and joins from the start, because the engine is barely more complex and migrating stored definitions later is the harder path. OK to change that decision?
2. **Who creates workflows.** Proposed: every user, for their own files, with administrator-only nodes. Alternative: administrators only, until there is demand.
3. **Default trigger.** Proposed: "File ready" (after thumbnails and date taken are read, at most 2 minutes) rather than "File uploaded", so conditions on dimensions and dates work. Fine as the default?
4. **Canvas library.** Vue Flow for stage 2, since Nuxt UI has nothing for graphs. OK to take that dependency?
5. **Workflow-caused events.** Proposed: they may start other workflows up to depth 3, never the same one. Or should workflow changes never start any workflow?
6. **Private networks.** Proposed: outbound HTTP to private addresses is off by default. Turn it on for your setup (for example, a home Discord bot or n8n on the LAN)?
7. **History retention.** 30 days for succeeded runs and 90 for failed ones?
8. **Name in the UI.** "Automations" in the sidebar and pages, "workflow" for one automation in the docs and API?
