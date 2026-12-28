# Database-backed Interview Persistence

**Branch:** `feat/database-persistence`
**Description:** Add a local ASP.NET Core backend-for-frontend (BFF) with Keycloak authentication and PostgreSQL interview persistence, including recoverable import of existing browser data.

## Goal

Support multiple private interviews per account without silently losing notes or overwriting concurrent edits. Preserve the existing interview workflow and prepare catalog and interview records for future authorized AI search without implementing search, RAG, embeddings, or vectors.

## Agreed scope and design

- One ASP.NET Core BFF owns the browser-facing interface, authentication, authorization, interview logic, and persistence; there is no separate interview backend. Use EF Core/Npgsql with PostgreSQL. Run PostgreSQL and Keycloak in Podman; run the BFF and Vite on the host. Vite proxies BFF requests during development; the BFF serves the built React app.
- The BFF uses Keycloak password sign-in via OpenID Connect authorization code flow with PKCE. Keep tokens and credentials server-side, use an `HttpOnly`, same-origin session cookie and antiforgery protection, and do not expose database credentials or tokens to React. Keycloak administrators create users and reset passwords; self-registration is disabled. Only explicitly authorized users may use the app.
- Use `localhost` and loopback-only bindings. The user accepts HTTP without TLS, unencrypted real candidate data, and no backups **only for this local installation**. These exceptions do not apply to a shared or remote deployment and depart from the security defaults in the original ADR. Candidate data is necessarily displayed in the browser; it is not protected from someone with local disk or browser-profile access.
- Sessions have no inactivity timeout but expire at an absolute maximum of 12 hours. Signing out ends both BFF and Keycloak sessions. Recheck current user and application authorization on each protected server request; revocation takes effect at the next check, and Keycloak unavailability fails closed. An unexpired token or cookie alone must not establish current authorization.
- Each interview belongs to one authenticated account; there is no sharing. Accounts may own multiple interviews. The candidate name belongs to an interview, not a shared candidate profile. There is no formal finish or lock state. Starting a new interview preserves previous interviews; deletion is separate and confirmed.
- Developers maintain the question catalog in application files. Store immutable catalog versions, including wording and scoring rules, in PostgreSQL so each new interview continues using its original version. Keep scores and notes relational, derive recommendations using the applicable version, and enforce item/version relationships.
- Server time determines a running timer. It continues across browser closure or disconnection; start and pause require the server. Visual ticks do not cause per-second database writes.
- Allow editing an already-open interview while disconnected. Keep an unencrypted browser draft of unacknowledged edits, warn about local exposure, and retain it across crashes for the same owner to recover after sign-in. Require save, recovery export, or explicit discard before ordinary sign-out when a draft exists. Creating, opening, deleting, and changing timer state require the server.
- Use optimistic concurrency. If two tabs edit the same interview, retain the unsaved draft, show saved and draft values, and require an explicit resolution and save. Never silently overwrite or retry a stale write.
- Retain records until explicitly deleted. After confirmed deletion, remove the server record and matching draft in the current browser; warn that other browser drafts and downloaded recovery exports remain outside its control. A stale draft must not silently recreate a deleted interview. Support user-triggered recovery exports only, not routine exports or automatic backups.
- Import legacy browser data only after authentication, preview, and explicit confirmation. Preserve the original until the user verifies success and confirms deletion. The legacy schema contains neither an owner nor a catalog version: assign ownership explicitly to the current account, warn that the original wording/version is uncertain, use a reviewed item-ID mapping, and block unknown IDs rather than dropping evidence. Use an owner-scoped import ID and transactional receipt for safe retries.
- Preview elapsed time for an imported running timer using its legacy timestamp and require confirmation. If the timestamp is missing, invalid, or in the future, require the user to enter a corrected remaining time; preserve the original record.
- If Keycloak state is lost, fail closed. Document an explicit local-administrator ownership-repair operation using verified old and new identity identifiers; never automatically match by name or email. Do not promise recovery when required identity information has been lost.

## Implementation Steps

### Step 1: Establish the local BFF and Keycloak integration
**Files:** `server/InterviewKit.Bff/`, `server/InterviewKit.Bff.Tests/`, `server/InterviewKit.sln`, `compose.yaml`, `.env.example`, `.gitignore`, `vite.config.ts`, `README.md`

**What:** Create the .NET BFF and test project. Configure Podman-compatible local PostgreSQL and Keycloak services with pinned versions, persistent development data, loopback-only exposure, restricted Keycloak administration, and secrets outside source control. Configure the BFF's OIDC code flow with PKCE, server-side token storage, cookie session, antiforgery, 12-hour absolute session limit, app-access checks, and combined BFF/Keycloak logout. Check the current Keycloak user and application grant for every protected request; fail closed if the check cannot be completed. Configure Vite's same-origin proxy and built React static hosting. Guard the HTTP-only local configuration against non-loopback use; do not claim production readiness.

**Testing:** Build the BFF. Test login, logout, CSRF rejection, closed registration, unauthorized users, server-only tokens, the absolute session limit, and revoked or disabled access on the next protected request. Verify Keycloak unavailability denies protected server access, no secrets are committed, loopback restrictions are enforced, and both development proxy and built-app hosting work with the documented local setup.

### Step 2: Add owner-scoped persistence and immutable interview templates
**Files:** `server/InterviewKit.Bff/Persistence/`, `server/InterviewKit.Bff/Interviews/`, `server/InterviewKit.Bff/Contracts/`, `server/InterviewKit.Bff.Tests/`, `src/interviewData.ts`

**What:** Add reviewed EF Core migrations and model interviews, immutable application-managed template versions, and one evidence row per interview/item. Use stable authenticated issuer and subject identifiers for ownership, score constraints, and composite foreign keys ensuring evidence belongs to the interview's template. Add owner-scoped create/list/read/update/delete operations, an aggregate revision for conflict detection, and transactionally saved evidence. Preserve the original scoring behavior through versioned rules rather than only versioning question text. Derive timer state from server UTC and persist start/pause transitions, not display ticks. Document a restricted, auditable administrator repair procedure for identity loss with explicit old/new IDs.

**Testing:** Apply migrations to a fresh PostgreSQL instance; verify repeatable catalog seeding, immutable historical wording and scoring behavior, and a migration upgrade. Test owner isolation, access revocation, score and foreign-key constraints, atomic saves, stale revisions, timer start/pause/reopen and clock edges, deletion, and explicit identity repair. Verify candidate notes and credentials are not logged.

### Step 3: Add the interview workflow and recoverable drafts
**Files:** `src/App.tsx`, `src/api/`, `src/state/`, `src/components/`, `src/App.css`, `src/index.css`, `src/**/*.test.ts`, `src/**/*.test.tsx`, `package.json`, `package-lock.json`, `vite.config.ts`, `README.md`

**What:** Add sign-in/sign-out, a private interview list, create/resume, and clear saving, offline, and conflict states while preserving navigation, scoring, recommendation, print, and existing timer behavior. Preserve the legacy storage record non-destructively from the first server-enabled client, including malformed data, before the import UI is introduced. Keep only unacknowledged edits in a local owner-associated draft; require reauthentication to recover it and explain that local files remain readable on this unencrypted machine. Prevent a draft from appearing to another account, being silently discarded, overwriting newer data, or recreating a deleted interview. Show saved and draft values during conflicts and require an explicit resolution. Implement only user-triggered recovery export.

**Testing:** Add focused tests for create/resume, owner isolation, autosave, failed requests, browser restart, account switch, logout with unsaved edits, field-level conflict resolution, stale drafts after deletion, and timer behavior without per-tick writes. Verify offline edits work only for an already-open interview and that server operations fail closed when Keycloak is unavailable. Test that the legacy record survives startup unchanged, including malformed input. Run the frontend build, lint, focused tests, and BFF tests.

### Step 4: Add explicit legacy import and local operational guidance
**Files:** `src/import/`, `src/api/`, `src/App.tsx`, `server/InterviewKit.Bff/Imports/`, `server/InterviewKit.Bff/Persistence/`, `server/InterviewKit.Bff.Tests/`, `README.md`, `docs/adr/0001-interview-data-persistence.md`

**What:** Detect and preserve the `senior-dotnet-interview-kit:v1` record. Offer an authenticated preview, warning about uncertain template provenance and mapping legacy IDs explicitly; block unknown IDs and invalid evidence without losing the source. Validate both client and server inputs, show the calculated legacy timer and require confirmation or an explicit corrected remaining time, and make the import transactional and idempotent per owner and import ID. Only offer removal of the local source after confirmed successful import. Document the Podman setup, local Keycloak user creation/password reset, access grants, identity repair, recovery exports, retention/deletion limitations, no-backup data-loss risk, and the HTTP/unencrypted local-only security exception. Do not document backup/restore as an implemented feature.

**Testing:** Test valid, empty, malformed, unsupported-version, unknown-item, invalid score, missing/future timestamp, corrected timer, interrupted, and repeated imports. Verify no partial or duplicate interview is created, the user sees version uncertainty, the original survives failure and remains until explicit post-success confirmation, and recovery exports contain the data needed for recovery. Run the documented clean local setup, migrations, frontend validation, BFF tests, and PostgreSQL/Keycloak integration tests.

## Risks and future work

- HTTP, unencrypted notes/drafts, a 12-hour session, and no backups mean anyone with sufficient local access may read the data, and machine, database, or identity-store loss may be permanent. Account privacy applies to the app's authorization, not protection from the machine administrator. The user accepts these risks for this local installation only.
- Identity repair is a privileged local operation, not a guarantee of recovery. No automatic remapping by name or email is allowed. A shared, remote, or production deployment requires a separate security, TLS, encryption, backup, retention, and identity review.
- Future AI search may use both the question catalog and interview notes. A later design must preserve owner authorization, account for source revisions and deletion, and decide privacy, retention, embedding, retrieval, and evaluation requirements before selecting a vector store. No AI or vector infrastructure is included now.

## References

- [ASP.NET Core OpenID Connect](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/configure-oidc-web-authentication?view=aspnetcore-10.0)
- [ASP.NET Core antiforgery](https://learn.microsoft.com/en-us/aspnet/core/security/anti-request-forgery?view=aspnetcore-10.0)
- [Keycloak container guide](https://www.keycloak.org/server/containers)
- [EF Core optimistic concurrency](https://learn.microsoft.com/en-us/ef/core/saving/concurrency)
- [Npgsql EF Core provider](https://www.npgsql.org/efcore/)
- [PostgreSQL constraints](https://www.postgresql.org/docs/current/ddl-constraints.html)
