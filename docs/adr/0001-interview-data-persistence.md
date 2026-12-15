# ADR 0001: Persistence for interview data

- **Status:** Proposed
- **Issue:** #1 (no parent PRD)
- **Date:** 2026-12-15

## Context and current state

The app is a static React/Vite client with no API, authentication, or server-side
storage. The interview question catalog (sections, prompts, follow-ups, evidence
signals, weights, optional flags, and item kinds) is TypeScript data in
`src/interviewData.ts`; it is not user-edited or persisted.

`src/App.tsx` stores one JSON session under
`senior-dotnet-interview-kit:v1` in `localStorage`. It contains candidate and
interviewer names, interview start time, active item ID, per-item notes and
1–5 scores, remaining seconds, timer-running state, and the last timer tick.
React writes the whole state after each change, including timer ticks. Reset
deletes the key. A malformed record is removed and reset; an unsupported
version is ignored and reset in memory. There is no session list,
cross-device sharing, backup, or recovery. Thus
candidate names and evidence are sensitive data on a shared browser profile,
and concurrent interviews in that profile overwrite one another.

An interview lasts about 60 minutes and captures at most one note and one score
per catalog item, plus a small amount of session metadata. Notes have no
application-level length limit. Expected
volume is low (dozens of items per interview); notes and scores are written
interactively and read for resume, print, and recommendation calculation.
Cross-interview reporting and history are future needs, not current app
features. The recommendation is currently derived from scored evidence and
hard-coded weights/thresholds; it is not an independently entered value.

## Decision

Use **PostgreSQL**, accessed only through an authenticated server API and a
repository/service layer. Prefer a managed PostgreSQL offering in the eventual
deployment environment; the app has no deployment target today, so provider,
region, and pricing must be selected when that environment is known. Keep
question content versioned with the application initially; persist the template
version and item IDs with each interview. Normalize interviews and evidence;
use JSON only for immutable item snapshots if historical wording must remain
available after a template changes.

PostgreSQL is the best fit for related interview/evidence records, constraints
on scores and ownership, atomic saves, and likely future filtering and
reporting. Its transactions allow an interview and its evidence to be saved
consistently, while its relational model makes queries such as completion by
section and evidence score distributions straightforward. A managed service plus
migrations adds operational work and cost compared with the current static
app, but avoids building durability, access control, backups, and sharing on
top of browser storage.

| Criterion | Relational (PostgreSQL) | Document database |
|---|---|---|
| Current shape | Fits a session and many separately scored evidence items; foreign keys and checks protect their relationships. | A whole interview document resembles the current JSON blob and is easy to load/save. |
| Consistency | Transactions and uniqueness constraints suit concurrent edits and complete saves. | Atomic single-document writes are convenient, but multi-document reporting or shared catalog data can need more coordination. |
| Queries/reporting | Natural joins and aggregates for section, candidate, and history reporting. | Good for fetching whole sessions; cross-session and cross-item aggregation is less natural. |
| Schema flexibility | Explicit migrations make changes deliberate; JSONB can hold optional historical snapshots. | Flexible fields ease early iteration but can leave inconsistent records and validation spread across the app. |
| Operations/cost | Managed PostgreSQL has predictable operational needs and cost; provider is undecided. | Managed document services can reduce administration, but pricing and vendor-specific query behavior depend on provider. |

A document database remains reasonable if interviews must be strictly
self-contained documents and whole-session reads dominate permanently. That
is not enough benefit to outweigh relational integrity and likely reporting.
Revisit the provider and deployment cost once hosting, expected concurrency,
and data-residency requirements are known; no database product should be
selected solely from the current static client.

## Conceptual model

- **Tenant/user** (future, required before shared server storage): authenticated
  owner or organization. Every interview is scoped to an owner; authorization
  is enforced by the API, not by client-supplied IDs alone.
- **Interview template/version**: stable template ID and version. Sections and
  items have stable IDs; section membership, item kind, prompt, weight, and
  scoring configuration belong to that version. Catalog content remains
  application-managed initially rather than editable database data.
- **Interview**: UUID, owner ID, template ID/version, candidate name as entered
  for this interview, optional interviewer identity/name, started/completed
  timestamps, status, active item ID, and remaining timer seconds. Treat the
  candidate name as an interview snapshot, not a global candidate identity;
  introduce a separate candidate entity only if reusable candidate profiles
  become a real requirement. Do not persist a ticking timer or trust client
  wall-clock values as authoritative.
- **Evidence**: one row per interview and template item, keyed by
  `(interview_id, item_id)`, with nullable notes, nullable score, and
  `updated_at`. The composite reference must ensure the item belongs to the
  interview's template version. Keep scores as integers constrained to 1–5;
  enforce interview ownership through the parent relationship and API.
- **Recommendation**: derive from the evidence and scoring rules for the
  interview's template version. Do not store a duplicate computed value
  initially. If an auditable final decision is later required, store a
  completion-time snapshot with calculation/template version and distinguish
  it from the calculated recommendation.

Index interviews by `(owner_id, started_at DESC)` for history and by status if
an active-session view is added. The evidence primary key supports item
lookups; add an index on `(item_id, score)` only when reporting demonstrates a
need. Keep ordinary notes as text, not JSON. Use database constraints for
score range, required ownership, unique evidence per item, and valid
template/item relationships; validate request shape and authorization at the
API boundary as well.

## Evolution and browser-data migration

Use reviewed, checked-in SQL migrations (or an equivalent migration tool
integrated with the chosen server stack). Apply migrations in CI against an
ephemeral PostgreSQL instance and in local development through a reproducible
container setup. Test upgrade paths and key constraints; back up before
production migrations. Use expand/migrate/contract for changes that overlap
with running app versions. Never edit an already-applied migration; add a
forward migration and document rollback or restore steps.

The first server-enabled client should recognize local schema version 1, keep
the existing record until an authenticated user explicitly chooses to import,
validate it, and submit it through the API. Map item IDs with an explicit
compatibility mapping from local schema version 1 to the target template
version; the stored record does not identify a catalog version, so do not infer
one. Surface unsupported IDs or invalid values for recovery instead of
silently dropping notes. Make import idempotent with a generated migration ID,
show success only after the server confirms the transaction, and offer
export/retry if upload fails. Delete local data only after explicit user
confirmation following a verified successful import. The stored record also
has no established user identity, so the import flow must define identity
matching and legacy item mapping before it can be enabled.

## Security, operations, and risks

Interview notes can contain personal or sensitive employment information.
Require authentication and per-owner authorization, TLS, least-privilege
database credentials, encrypted storage/backups, and safe secret management.
Do not expose database credentials to the browser. Avoid logging note bodies;
provide access, export, and deletion controls, and establish a retention period
with the product owner before launch. Define backup frequency, restore
procedure, and recovery objectives before storing production interviews.

Main risks/assumptions: the hosting environment, tenant model, retention/legal
requirements, concurrency, and reporting needs are unknown; PostgreSQL does
not itself solve authorization or browser migration. The proposal assumes
authenticated server-side access and low initial volume. A managed database
cost and API hosting are additional to the current static deployment.

## Follow-up implementation stories

1. Decide hosting, identity/tenant boundaries, retention policy, and export/delete
   requirements.
2. Add an API, authentication/authorization, PostgreSQL schema, migrations,
   repository/service layer, and integration tests.
3. Replace local-only writes with server-backed save/resume and conflict/error
   handling while preserving offline recovery.
4. Add explicit, validated, idempotent import/export for `localStorage` v1.
5. Add operational monitoring, backup/restore drills, and history/reporting
   only against confirmed product requirements.

No production database integration is part of this spike.
