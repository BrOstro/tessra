# ADR 0012: Automation workflows

- **Status:** Proposed for 0.3
- **Date:** 2026-11-30

## Context

Workflows are the feature that sets Tessra apart (PROJECT.md §10). The durable job queue (ADR 0009) and compiled-in plugins (ADR 0010) exist, so workflows build on them. Plugin authors will depend on the node contract and the values passed between steps, and intake processing touches the upload path, so these need to be settled before code is written. An architecture review of the first draft required 28 corrections and a delivery order, all applied. The full design is in [docs/workflows.md](../workflows.md).

## Decision

- **Workflows are a trigger and a DAG of steps,** stored as canonical JSON. Users edit a draft; publishing validates it into an immutable revision, and runs use the revision they started with. Revisions are never upgraded silently.
- **Dependencies come from edges only.** A step runs when all incoming edges are settled and one was activated; otherwise it is skipped and the skip propagates. References may point only at ancestors. One step runs at a time per run, in an order fixed by topological depth and step id.
- **Values are literals, typed references or explicit templates,** with missing, `null`, empty, `false` and `0` kept distinct. Required inputs that are missing fail the step. Existing resources are referenced by stable id.
- **Nodes are a serializable descriptor plus an executor,** registered by plugins. Descriptors declare kind, effects, retry safety, resource class, settings schema, outputs and ports, and are the shape external workers will use later. Step runs record the node version and plugin release that ran.
- **One durable job per step.** Wait continuations are queued jobs with a due time, holding no worker. Runs and steps have explicit `retrying`, `waiting` and `completed_with_errors` states.
- **Internal mutations are operations with durable keys,** recorded in the same transaction, so Save file and Create share link take effect once. External effects are keyed or declared unsafe, and possible duplicates are shown.
- **A run's subject is fixed at start.** File-changing nodes take an explicit target that defaults to it. Concurrent changes to one file go through a per-file lock and revision checks.
- **Intake workflows** run between upload and save. Uploads get stable reserved links at once (upload profiles may add a bounded wait). Only one primary Save can commit per run. A run that doesn't save the primary file sends the received content to private quarantine by default; saving unprocessed content must be chosen explicitly.
- **Loops are stopped by ancestry and depth.**
- **Files gain fields and attachments,** private on shares by default and with recorded provenance. Large outputs travel as working attachments.
- **Connections** are plugin-defined, used through capabilities such as `ai.chat`, with encrypted secrets, scoped access, usage limits, revisions and dependency tracking.
- **Retention is split:** working files, failed-intake recovery, quarantine, execution lifetime and run history each have their own setting, and workflows choose how much history to keep.
- **Testing uses a run-scoped workspace** so simulated changes are visible to later test steps without touching real files.
- **Delivery:** the engine, contracts and a basic Vue Flow canvas first, proven by a manual library workflow; then intake and quarantine; then fields, attachments, connections, OCR and AI.

## Consequences

- More engine work up front (operations table, file locks, overlay for tests, quarantine) in exchange for correctness the node catalog can rely on.
- One job per step costs queue round trips for cheap steps. Batching can come later without contract changes.
- Delivery stays at least once. Unsafe external nodes can repeat after a crash; this is declared, not hidden.
- Quarantine lives on local disk and is not in backups.
- Plugins still run with full trust; review remains the control until external workers exist.
- Uploads gain a pending state, upload profiles gain intake settings, and the job queue gains priorities and resource-class limits (ADR 0009).
