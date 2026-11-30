# ADR 0012: Automation workflows

- **Status:** Proposed for 0.3
- **Date:** 2026-11-30

## Context

Workflows are the feature that sets Tessra apart (PROJECT.md §10): sort, tag, share and notify automatically when files arrive. The durable job queue (ADR 0009) and compiled-in plugins (ADR 0010) now exist, so workflows can build on them instead of adding their own machinery. Plugin authors will depend on the node contract and the data passed between steps, so those need to be settled before code is written. The full design is in [docs/workflows.md](../workflows.md).

## Decision

- **A workflow is a trigger and a graph of steps,** stored as canonical JSON (`schemaVersion: 1`) in immutable revisions. A run always uses the revision it started with.
- **Branching from the first schema.** Conditions and switches choose ports; a step runs once all its incoming edges are settled and one was activated, so branches can join. No cycles, loops or code. This replaces the earlier plan of linear workflows until 0.5.
- **Every step is a plugin node,** registered with `AddNode` in `Tessra.Plugins`. Built-in nodes live in a `tessra.core` plugin and use the same contract as community nodes. A node declares its kind, effects, settings record (from which Tessra generates the JSON Schema and the form), outputs, ports, retry policy and timeout, and has a major `Version` pinned by each revision, with an optional settings upgrade from older versions.
- **Values are typed references and logic-free templates.** Nothing user-supplied is evaluated as code.
- **Each step with effects is its own job** on the existing queue, deduplicated per run and step and fenced by the lease token. Pure steps that follow run in the same job. Steps run one at a time per run, in a fixed order.
- **Safe to repeat.** Each step gets an idempotency key that is the same on every attempt. Core actions check before acting; external calls send the key. A failed run can be retried from the failed step.
- **Every user can create workflows** for their own files; some nodes are for administrators only.
- **Runs act as the workflow's owner,** through a file API scoped to that owner. Workflow-caused events carry an origin; a workflow never starts from its own changes and chains stop at depth 3.
- **Outbound HTTP goes through one client** that refuses private addresses by default and caps time and size. Secrets are encrypted with Data Protection and never returned or logged.
- **Staged delivery.** Engine, built-in nodes and a list editor first; then a canvas editor (Vue Flow), schedules and webhooks; then OCR, AI and the external worker protocol.

## Consequences

- The engine handles joins and skipped branches from the start, which costs a little more now and avoids migrating stored definitions later.
- The list editor can't show every graph the engine accepts; those open read-only until the canvas exists.
- Delivery is still at least once. An external call can repeat after a crash between the call and recording it; receivers are told to deduplicate on `Tessra-Delivery`.
- Community nodes run with full trust, like every plugin. Review stays the control until the external worker protocol exists.
- Upload events need `source` and `tokenId`, a new `file.processed` event is written once processors finish, and the job queue gains per-type concurrency limits.
