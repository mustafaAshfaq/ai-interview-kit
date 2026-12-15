# Local authenticated private interviews

This is an opt-in, local-only preview for authenticated private interviews. It
uses Keycloak for sign-in and PostgreSQL for both Keycloak and interview data
in separate local database services. The BFF and Vite run on the host. Use
synthetic data only; the existing browser interview is unchanged unless you
explicitly import it and later confirm deletion after verifying the imported
copy.

## Local bootstrap

Requirements: Podman with `podman compose`, .NET 10 SDK, Node.js, and npm.

1. Copy `infra/local/.env.example` to `infra/local/.env`. Set all three
   password values to locally generated, unique values; do not commit `.env`.
2. Start the local identity provider, Keycloak database, and interview database:

   ```sh
   cd infra/local
   podman compose up -d
   ```

3. Open `http://127.0.0.1:8080`, sign in as `local-admin` using the bootstrap
   password, and create the `interview-kit` realm. In Realm settings, disable
   user registration. In Realm settings > Sessions, set **SSO Session Idle**
   to 13 hours and **SSO Session Max** to 12 hours. The longer idle limit
   ensures the absolute maximum, rather than inactivity, ends a session first.
   Leave client session timeout overrides unset so they inherit the realm
   settings.
4. In the realm, create the realm role `interview-kit-user`. Create an OIDC
   client `interview-kit-bff` with client authentication and standard flow
   enabled; disable direct access grants. Add this redirect URI:
   `http://127.0.0.1:5080/signin-oidc`. Generate a client secret.
5. Create a second confidential OIDC client, `interview-kit-admin-api`, with
   service accounts enabled. Assign its service account the `view-users`,
   `query-users`, and `view-realm` client roles from `realm-management`.
   The BFF uses this client to fetch each user's current enabled state and
   realm-role mappings on every protected request.
6. Create users through the Keycloak administrator console. Grant
   `interview-kit-user` only to accounts allowed to use the preview. Users
   cannot self-register. Administrators manage credentials and password resets.
7. Store both generated client secrets in .NET user-secrets (not in source or
   browser code). Store the interview database connection string there too:

   ```sh
   dotnet user-secrets set "Authentication:ClientSecret" "<BFF client secret>" \
     --project server/InterviewKit.Bff
   dotnet user-secrets set "Keycloak:AdminClientSecret" "<admin API client secret>" \
     --project server/InterviewKit.Bff
   dotnet user-secrets set "ConnectionStrings:Interviews" \
     "Host=127.0.0.1;Port=5433;Database=interviews;Username=interview_kit;Password=<interview database password>" \
     --project server/InterviewKit.Bff
   ```

8. Build the React app before starting the BFF so the BFF can serve its
   production-built files, then start both host processes:

   ```sh
   npm install
   npm run build
   dotnet run --project server/InterviewKit.Bff
   ```

   In a second terminal, run `npm run dev`. Open
   `http://127.0.0.1:5173/preview`, sign in, and create or resume a private
   interview. If this browser has a v1 interview saved at `/`, the authenticated
   preview offers a separate preview and explicit import. Review the record and
   confirm before importing; the original stays in browser storage until you
   open and verify the imported interview and explicitly confirm deletion.
   Malformed or unsupported records cannot be imported, but can be exported as
   a recovery copy. Vite proxies `/bff` requests to the BFF. The built app is
   also served by the BFF at `http://127.0.0.1:5080/preview`.

The BFF applies checked-in PostgreSQL migrations on the first private interview
request and seeds the immutable v1 template repeatably. Template catalog
changes require a new version; never overwrite a stored version. Export a
reviewed snapshot with `npm run export:interview-template -- v2` for the next
catalog version, then commit it alongside the prior version.

## Repairing ownership after identity loss

The local administrator may repair ownership only after verifying the exact old
and new Keycloak subject IDs from trusted identity records. The old account may
no longer exist in Keycloak, so verify its subject from a trusted pre-loss
record; if either identity cannot be verified, stop. Do not infer identity or
select interviews by candidate name, account name, or email. If identity or
data cannot be verified, loss may be permanent; this installation has no
backups.

The new subject must still identify an enabled Keycloak user with the
`interview-kit-user` role. From an interactive local terminal, select each
interview by its exact UUID:

```sh
dotnet run --project server/InterviewKit.Bff -- repair-interview-ownership \
  --verified-old-subject "<verified-old-subject>" \
  --verified-new-subject "<verified-new-subject>" \
  --interview-id "<interview-uuid>" \
  --interview-id "<another-interview-uuid>"
```

The command is not an HTTP endpoint and refuses redirected/non-interactive
input. It displays the selected IDs and requires typing
`TRANSFER <new-subject> <count>` before it proceeds. The operation changes only
those records in one transaction; the transaction rolls back unless every
selected UUID belongs to the verified old subject and the audit event is
recorded. The database audit event stores the old/new subject IDs, selected
UUIDs, local operator account, and timestamp—not interview notes, credentials,
or tokens. Browser drafts are isolated by identity and are never transferred.

Run BFF tests with:

```sh
npm test
dotnet test server/InterviewKit.Bff.Tests
```

## Local-only security and data limits

Keycloak and PostgreSQL publish ports only on `127.0.0.1`; Kestrel binds only
to loopback, and the BFF rejects non-loopback peers. Vite also binds to
`127.0.0.1`. The preview uses HTTP without TLS and must never be exposed to
remote clients or used as a production deployment. Unencrypted data, local
HTTP, and no backups are accepted only for this loopback-only local
installation, not for shared or remote deployments. The session cookie is
HttpOnly and same-origin; OIDC tokens are held in a server-side ticket store.
CSRF tokens are required for sign-out. The BFF ends the Keycloak session
server-to-server before clearing its cookie; if Keycloak is unavailable,
sign-out reports an error and can be retried. Sessions have a fixed 12-hour
maximum with no sliding/inactivity renewal.

Disabling a Keycloak account or removing its preview role blocks the next
protected request; the BFF rechecks authorization with Keycloak on every
protected request.
If Keycloak cannot confirm current status, the BFF fails closed. CSRF-token
issuance and sign-out require an authenticated session but remain available to
revoked users so they can end their BFF and Keycloak sessions. Keycloak's admin
API client is privileged and its client secret must remain in local
user-secrets storage.

Both local PostgreSQL volumes are unencrypted and have no backup or recovery
configuration. Do not enter real candidate information. Interview records and
notes are stored server-side and scoped to the authenticated Keycloak subject;
the browser receives only that user's records. Writes use revision checks,
return conflicts rather than overwriting stale edits, and preserve the active
page's unsaved values when a save fails. There is no finish, lock, delete, or
general interview deletion flow. Browser localStorage is also unencrypted and
has no backup; use the recovery export before attempting to repair a damaged
record. Import is explicit, validates the complete record on the browser and
server, and uses an owner-scoped durable receipt so retrying an interrupted
request does not duplicate it. A v1 record cannot prove its original catalog
wording/version or its owner; only reviewed item IDs are mapped, and unknown
IDs or invalid evidence block import. Never treat the imported data as
verified until you inspect it. The original browser copy is retained unless
you verify the imported interview and explicitly confirm deletion.
