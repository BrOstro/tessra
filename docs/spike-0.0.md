# 0.0 architecture spike: findings

**Date:** 2026-11-27 · **Spec:** `PROJECT.md` §16 (0.0 exit gate)

## Results

| Question | Result | Evidence |
| --- | --- | --- |
| Nuxt SPA served by ASP.NET Core on one origin | ✅ | Deep links → `index.html`; `/api`, `/s`, `/d`, `/health` never shadowed (integration tests + container) |
| Same-origin cookie auth + CSRF | ✅ | HttpOnly/SameSite=Lax cookie; Origin + `X-Tessra-Request` enforced (tests). Dev proxy on :3000 verified end to end |
| Streamed upload, bounded memory, limit without Content-Length | ✅ | 1 GiB chunked upload through the container: RSS 67 MiB idle → ~110 MiB peak, SHA-256 of served bytes matches. Oversized chunked upload → 413 and no stored object (test) |
| Local storage adapter | ✅ | Staging file + fsync + atomic move; path containment; restart keeps links working |
| S3 adapter (single PUT + multipart, ranges, delete) | ✅ against SeaweedFS 4.55 | 20 KB and 25 MB uploads hash-match; ranged reads return 206 with correct bytes; delete removes object |
| ShareX response contract | ✅ shape / ⏳ real client | `url`, `thumbnailUrl`, `deletionUrl`, Problem Details `detail` returned. **A real ShareX import + capture still needs to be done on Windows** (template: `deployments/sharex/tessra-spike.sxcu`) |
| Container | ✅ | Multi-stage build, runs as UID 1654, port 8080, `/data` volume, health endpoints |

## Exit gate status

The exit gate is not fully met yet. It needs **one real ShareX upload through the container**, which requires ShareX on Windows (see README). Everything else in the gate is verified, and the ADRs are recorded in `docs/adr/`.

## Discoveries that affect the spec or backlog

- **.NET 11 has shipped (STS).** EF Core 11 packages target only `net11.0`, so NuGet's "latest" no longer works for .NET 10 LTS. Pin 10.0.x packages explicitly (done: EF Core / Mvc.Testing 10.0.15), and add a CI check so an unpinned upgrade can't slip in.
- **MinIO no longer publishes usable images** (`minio/minio` on Docker Hub is gone; quay.io requires auth). CI and the dev profile use SeaweedFS instead. The vendor matrix still needs AWS S3, R2 and B2 runs.
- **AWS SDK v4 checksum defaults** (CRC headers on every request) break some S3-compatible services. The provider sets `RequestChecksumCalculation`/`ResponseChecksumValidation = WHEN_REQUIRED`. Keep this in mind when testing vendors.
- **TypeScript 7 (native) is now `latest` on npm.** vue-tsc requires the JS compiler API, so the frontend pins TypeScript 5.9.3.
- **pnpm 11 blocks dependency build scripts** until approved (`allowBuilds` in `frontend/pnpm-workspace.yaml`): esbuild is allowed, vue-demi denied.
- **SQLite loses `DateTimeKind`**: a converter now returns UTC on read. Without it, API timestamps lacked `Z` and browsers would read them as local time.
- **Two auth schemes on one endpoint** both tried to challenge and crashed the response. Fixed with one policy scheme that picks Bearer or cookie per request.
- **Nuxt dev server** answered every request with "Dev server is unavailable" in the spike's sandboxed shell until it ran with `--no-fork`. This is probably environment-specific and unconfirmed on a normal workstation.
- **PDF inline under `CSP: sandbox`** is unverified; PDFs are attachment-only for now (ADR 0004).

## Deliberate spike shortcuts (must not survive into 0.1)

| Shortcut | Replaced by |
| --- | --- |
| Single admin password + single upload token from environment | A05: Identity, bootstrap secret setup, issued hashed scoped tokens |
| `EnsureCreated()` schema | A04: versioned EF migrations |
| No orphan reconciliation (crash between object write and commit) | A07 |
| Hand-written TS types in `useApi.ts` | Generated OpenAPI client |
| No CI | A03 |
| Object delete is inline best-effort after commit | A07/A13: scheduled cleanup with reference checks |
