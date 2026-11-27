# ADR 0002: UUIDv7 internal identifiers

- **Status:** Accepted
- **Date:** 2026-11-27

## Decision

Entity IDs are UUIDv7 values from `Guid.CreateVersion7()` (.NET 9+), which needs no extra dependency. They are time-ordered, so `ORDER BY Id` follows insertion time and gives stable cursor pagination with a built-in unique tie-breaker.

EF Core's SQLite provider stores `Guid` as uppercase `TEXT` by default. In the canonical string form the first 48 bits of a UUIDv7 are the millisecond timestamp in big-endian hex, so lexicographic `TEXT` order matches time order. We keep the default `TEXT` representation, which also stays readable in SQLite tooling.

Public capabilities (share and deletion tokens) are not IDs. They are separate 256-bit random values, Base64Url-encoded and stored as SHA-256 hashes.

## Consequences

- IDs leak their creation time to anyone who sees them. This is acceptable because IDs are never authorization secrets.
- A PostgreSQL migration would map to the native `uuid` type, whose ordering matches for v7.
