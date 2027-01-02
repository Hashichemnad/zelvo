# Identity and access (task A2)

Covers the non-functional requirements **Authentication** (SSO, mandatory MFA for agents and admins) and **Authorization** (role-based down to field level, least privilege), module 4's logins (single sign-on, email + one-time code, anonymous for public forms) and the six personas. UAE PASS is task D3 (`uae-pass.md`); API keys and OAuth clients for integrations are task E1.

## Pieces

| Piece | Where | Does |
| --- | --- | --- |
| Keycloak, one realm per tenant | `zelvo-<tenant slug>`, created by `migrate` | Who the person is: passwords, email one-time codes, authenticator apps, brute-force protection, sessions, English and Arabic sign-in pages |
| Zelvo Keycloak extension | `src/keycloak` (Java, built into `zelvo/keycloak`) | Sign-in with a one-time code sent by email; the `zelvo` login and email theme |
| API | `src/api/Zelvo.Api/Identity` | Accepts only tokens of the request tenant's realm; Zelvo user records, roles, permissions, field rules |
| Web app | `src/web/src/lib/auth`, `src/web/src/app/auth` | Server-side session (backend-for-frontend); the browser never holds a token |

## Realms (product owner decision 2026-11-13: one realm per tenant)

`migrate` (`KeycloakRealmProvisioner`) creates or updates each tenant's realm, so it is repeatable on every start:

- Security: brute-force protection (5 failures, growing wait), password policy (12+ characters, not the username or email, not the last 3), `sslRequired=external`, registration off, access tokens 5 minutes, SSO idle 30 minutes and maximum 12 hours, refresh tokens rotated and single-use.
- English and Arabic, login and email theme `zelvo`, the installation's SMTP server.
- Clients: `zelvo-web` (confidential, authorization code + PKCE S256, exact redirect URI, adds the `zelvo-api` audience and a hard-coded `zelvo_tenant_id` claim) and `zelvo-api` (audience only).
- Browser flow `zelvo browser`:
  - existing session cookie, **or**
  - level 1: password **or** email one-time code ("Try Another Way"), then
  - level 2, only when the client asks for `acr_values=mfa`: a code from an authenticator app (TOTP). Staff without one are asked to set it up.
  - `acr` in tokens: `pwd` after level 1, `mfa` after level 2 (`acr.loa.map`).
- The master-realm service account `zelvo-provisioner` gets `view/manage-realm`, `view/manage-users` and (from D3) `view/manage-identity-providers` on this realm only. The API uses it at run time to apply sign-in settings; `migrate` uses the bootstrap administrator once to set it up. Since Keycloak 26.8 the admin API accepts only tokens with the admin API audience, so the client also gets Keycloak's built-in `kc-admin-api` client scope (as `admin-cli` has by default).

## Email one-time code (product owner decision 2026-11-13: Keycloak extension)

Keycloak has no built-in authenticator that emails a sign-in code (checked against the running server: 26.7.5 before building, again on 26.8.2), so `src/keycloak` adds one, limited to that step. Its rules:

- Step 1 asks for the address; step 2 asks for the 6-digit code. Step 2 looks the same whether or not a code was sent, so the page does not reveal who has an account.
- Codes are random (`SecureRandom`), stored only as a salted SHA-256 hash in the Keycloak authentication session (server side), valid for 10 minutes, at most 5 tries, compared in constant time; a new code at most once a minute.
- **Who may sign in** (tenant setting, `PUT /api/v1/identity/settings`):
  - `KnownUsers` (default): only existing accounts.
  - `AllowedDomains`: also anyone with a listed domain (exact match, for example `ajman.ae`); their account is created **after** a correct code, as a requester.
  - `Anyone`: any address (public portals).
- Entering a correct code also marks the address as verified. It is one factor: staff still need the second.
- Tests: `mvn verify` (policy, codes, and the sign-in steps against mocked Keycloak services), plus the end-to-end tests below.

## The API

1. `TenantResolutionMiddleware` sets the tenant (header or installation default).
2. `ZelvoBearerHandler` checks the bearer token: issuer must be **this tenant's** realm (`Identity:PublicUrl/realms/zelvo-<slug>`), audience `zelvo-api`, signature with that realm's keys (fetched over `Identity:InternalUrl`, cached), lifetime, and `zelvo_tenant_id` equal to the tenant. A token of another tenant is invalid whatever header is sent.
3. `CurrentUserMiddleware` finds the user's Zelvo record by `sub`, creating it at the first sign-in **as a requester** (least privilege), copies the email from Keycloak, refuses disabled users (403 `user-disabled`) and works out the permissions that apply.
4. Endpoints declare `RequirePermission("<key>")`. When the user holds the permission only through a role that needs a second factor and the token's `acr` is not `mfa`, the API answers 401 `mfa-required` with `WWW-Authenticate: Bearer error="insufficient_user_authentication", acr_values="mfa"` (RFC 9470). The web app then signs in again asking for `acr_values=mfa`.

`GET /api/v1/me` returns the user, their roles, the permissions that apply now, those that would apply after a second factor (`pendingPermissions`), and `mfa: { satisfied, required }`.

### Roles and permissions: data, not code

| Persona | Role key | Second factor | Default permissions |
| --- | --- | --- | --- |
| End user / customer | `requester` | no | none (self-service only) |
| Agent | `agent` | **always** | `users.read` |
| Team lead / supervisor | `team-lead` | **always** | `users.read` |
| Approver | `approver` | no (admin may require it) | none |
| Tenant administrator | `tenant-admin` | **always** | all |
| Executive / auditor | `executive-auditor` | no (admin may require it) | `audit.read`, `users.read` |
| Auditor (task Q2) | `auditor` | always | Read permissions, `reports.all` and `evidence.read`; changes nothing. For assessors and internal auditors |

- The catalog of what can be granted is code (`PermissionCatalog`): permission keys and resources with fields. Each module adds its own.
- What each role holds is data (`roles`, `role_permissions`, `role_field_rules`), changed by tenant administrators through `/api/v1/roles` and Settings → Roles (task B2, which also adds custom roles) and audited field by field.
- Defaults are given once per tenant (`role_default_grants` remembers them), so a later release adds new defaults without undoing an administrator's change.
- Guards: tenant administrators always keep `users.manage` and `roles.manage` (409 `role-locked`); agents, team leads and tenant administrators always need a second factor (409 `role-mfa-locked`); a tenant always keeps one active tenant administrator (409 `last-tenant-admin`); nobody disables themselves.

Permissions in A2: `tenant.manage`, `translations.read`, `audit.read`, `users.read`, `users.manage`, `roles.manage`, `identity.manage`. B2 adds `directory.read` (agents, team leads, administrators, executives/auditors) and `directory.manage` (administrators); see `directory-assignment.md`. B1 adds `incidents.read`, `incidents.create`, `incidents.edit`, `incidents.assign` (agents and team leads) and `incidents.major` (team leads), `incidents.read` for executives/auditors, and the `incidents` field resource; see `tickets.md`.

### Field-level access

For each field of a resource in the catalog, a role's access is its explicit rule (`Hidden`, `Read`, `Edit`) or, without one, what its permissions give: read with the resource's read permission, edit with its edit permission. **Sensitive fields (personal data) are hidden unless a rule grants access.** The user gets the highest access of the roles that apply now. Fields the API never changes are at most `Read`.

- Responses leave hidden fields out (`FieldFilter.Apply`).
- Changes to fields without `Edit` are refused: 403 `fields-read-only` listing the fields.
- Showing personal data is audited (`users.personal-data.viewed`, category `View`).

First resource: `users` (`displayName`, `email` (sensitive), `emiratesId` (sensitive, from D3; Edit for tenant administrators), `status`, `roles`, `lastSeenAt`).

### Anonymous access

`AllowAnonymousAccess()` opens an endpoint to visitors without sign-in for public forms (complaints, inquiries; modules 2 and 3). The request still needs a tenant, and audit entries record the actor as anonymous. `GET /api/v1/tenant` uses it.

## Disabling people and ending sessions (task F7)

- Disabling a person (Settings → Users, `PATCH /users/{id}` with `status: Disabled`, or a bulk import) also disables their Keycloak user and ends every Keycloak session, in the same transaction as the change: when Keycloak refuses, nothing changes (502 `identity-provider-unavailable`). The API refuses the person's tokens at once (403 `user-disabled`), and the web session ends at its next token refresh, because Keycloak no longer accepts the refresh token. Enabling turns the Keycloak user on again. People disabled by the E7 directory sync are refused by the API at once; their Keycloak sessions end at the realm's idle time-out.
- Administrators end sessions: `POST /users/{id}/sign-out` (users.manage) for one person, `POST /identity/sign-out-everyone` (identity.manage) for everyone in the tenant, including themselves; people only, audited (`users.signed-out`, `identity.everyone-signed-out`).
- Realm settings written down explicitly (so a Keycloak upgrade cannot change them unseen): `maxLength(128)` in the password policy, `otpPolicyCodeReusable=false`, `otpPolicyLookAheadWindow=1`, `actionTokenGeneratedByUserLifespan=300`, `accessCodeLifespan=60`, the brute-force quick-login values, and realm events for 90 days.
- Email one-time codes live at most 10 minutes whatever the step's setting, and a new code does not reset the count of wrong codes for the sign-in.

## Password rules and sessions (task M3, decision 23)

Every realm's password policy (`KeycloakRealmProvisioner.PasswordPolicy`, written on every `migrate`):

`length(12) and maxLength(128) and notUsername and notEmail and passwordHistory(3) and passwordBlacklist(zelvo-common-passwords.txt) and zelvoContextWords` (and ` and zelvoBreachedPassword` when the operator turned the breached-password check on).

- **Common passwords (ASVS V6.2.4):** Keycloak's `passwordBlacklist` with `zelvo-common-passwords.txt`, the 100,000 most common passwords of 12 to 128 characters (the ones the length rule lets through), lower case, from the public-domain xato dataset through SecLists (MIT); in the Keycloak image at `/opt/keycloak/data/password-blacklists/`. Source and how it was made: `src/keycloak/password-blacklists/README.md`.
- **The organisation's own words (V6.1.2, V6.2.11):** the Zelvo Keycloak extension's policy `zelvoContextWords` refuses a password that contains, after folding (lower case; Arabic diacritics, tatweel and the alef, teh marbuta and yeh forms unified; only letters and digits kept), any of: the product name (Zelvo, زيلفو); the tenant's slug and its names in English and Arabic (realm attribute `zelvo.passwordContextWords.tenant`, written by `migrate`); the realm's display name, which is the published product name (F1); and the labels of the tenant's hosts (`zelvo.passwordContextWords.hosts`, written with the branding: the installation's address and verified custom domains). Each name is checked whole and word by word; words shorter than 4 letters and generic host parts (www, com, net, org, gov, edu, local, portal, support, help, status, auth) are left out. The username and email are refused by `notUsername` and `notEmail`.
- **Breached passwords (V6.2.12), optional, off by default:** `Identity:BreachedPasswords:Enabled` (Compose `ZELVO_BREACHED_PASSWORD_CHECK`, Helm `breachedPasswordCheck.enabled`) adds the policy `zelvoBreachedPassword`. Keycloak hashes the new password with SHA-1 and asks `GET /internal/passwords/pwned-range/{first 5 characters}` on the API's internal address (`ZELVO_PASSWORD_CHECK_URL`, header `X-Zelvo-Internal-Token` with `ZELVO_PASSWORD_CHECK_TOKEN`; 404 without the token or while the check is off; not routed by the proxy, not in the OpenAPI document). The API asks Have I Been Pwned's range API (`Identity:BreachedPasswords:RangeUrl`) with `Add-Padding: true` through the outgoing-request policy (HTTPS only, no redirects, no internal addresses unless `Identity:BreachedPasswords:Network:AllowedPrivateNetworks` lists a mirror) and passes the answer back; Keycloak compares the remaining 35 characters itself. Neither the password nor its full hash leaves Keycloak. When the range cannot be fetched the password is allowed and a warning logged, so sign-in never depends on the outside service.
- **Parallel sessions (V7.1.2):** at most `Identity:MaxSessionsPerPerson` (5; the development and demo Compose set 50 through `ZELVO_MAX_SESSIONS_PER_PERSON`, because their accounts are shared by many people and by the end-to-end tests running in parallel, which a limit of 5 made end each other's sessions; the hardened Compose and Helm keep 5) Keycloak sessions per person in a realm; a sign-in beyond it ends the oldest. Keycloak's user session count limiter (`user-session-limits`, "Terminate oldest session") is the last step of the `zelvo forms` part of the browser flow (password, email code, passkey) and of the UAE PASS after-login flow, added once and kept up to date. Each web session of the web app belongs to one Keycloak session and ends at its next token refresh when Keycloak ends it.
- The refusals have their own wording in the zelvo login theme and on the account setup page, in English and Arabic (`invalidPasswordBlacklistedMessage`, `invalidPasswordContextWordsMessage`, `invalidPasswordBreachedMessage`).
- Confirmed by the product owner with decision 23 (2026-11-29): the TOTP look-ahead window stays 1 (`otpPolicyLookAheadWindow`).
- Found against a real Keycloak 26.8.2: a realm update with `attributes` replaces all of them, so `migrate` keeps the realm attributes it does not set and the branding update sends the realm's attributes back with its own (otherwise the step-up map `acr.loa.map` would be lost). Test: `RealKeycloakPasswordPolicyTests` (opt-in, against a real Keycloak with the Zelvo image).

## The web app (backend-for-frontend)

- `/auth/login`: authorization code flow with PKCE, `state` and `nonce`, `ui_locales` = the page's language, `acr_values=mfa` when a second factor is needed. The pending sign-in is stored on the server for 10 minutes and used once; a short-lived cookie binds it to the browser.
- `/auth/callback`: checks state, PKCE and nonce, exchanges the code, asks the API for `/me`, and if the user's roles need a second factor that was not used, goes straight back to Keycloak for it. Then it creates the session.
- Sessions live in Valkey (database 1), keyed by a SHA-256 hash of a random 256-bit id. The browser gets only that id in an http-only, `SameSite=Lax`, `__Host-` cookie. Idle time-out 30 minutes and absolute 12 hours (`SESSION_IDLE_TIMEOUT_SECONDS`, `SESSION_ABSOLUTE_TIMEOUT_SECONDS`). Access tokens are refreshed on the server, once per session however many of the browser's requests ask at the same moment (`src/web/src/lib/auth/refresh.ts`): refresh tokens are single-use, so a second refresh with the same token is refused; requests in one web server share the refresh, and a refusal first looks in Valkey for the tokens another instance has just saved before ending the session.
- `/auth/logout`: POST only, same origin, with the session's CSRF token. It ends the Zelvo session and then the Keycloak session.
- `/bff/api/v1/...`: the browser's way to the public API. It adds the session's access token. Changing requests need the same origin and the `X-CSRF-Token` header.
- `/[locale]/account` shows the user, roles and second-factor status. `/[locale]/sign-in-problem` explains failed sign-ins. Both are in English and Arabic.

## Configuration

| Setting | Used by | Meaning |
| --- | --- | --- |
| `Identity__PublicUrl`, `KEYCLOAK_PUBLIC_URL` | API, migrate, web | Keycloak as browsers see it (token issuer) |
| `Identity__InternalUrl`, `KEYCLOAK_INTERNAL_URL` | API, migrate, web | Keycloak from the servers |
| `KEYCLOAK_PROVISIONER_SECRET` | API, migrate | `zelvo-provisioner` service account |
| `ZELVO_WEB_CLIENT_SECRET` | migrate, web | `zelvo-web` client in every realm |
| `Identity__Provisioning__Smtp__*` | migrate | Mail server for sign-in emails (Mailpit in development) |
| `ZELVO_DEV_USERS_PASSWORD` | migrate | **Development only:** one user per persona (`requester@zelvo.test`, `agent@`, `lead@`, `approver@`, `admin@`, `executive@`) |
| `SESSION_STORE_URL` | web | Valkey for sessions (required in production) |

## First administrator of a hardened installation (task M2)

Development and demo installations make their people with `migrate`; hardened installations get
their first tenant administrator from `Tenancy:Bootstrap:FirstAdminEmail`: created in the realm
without a password and with the required action `CONFIGURE_TOTP`, given the `tenant-admin` role,
and sent (by the operator) a one-time setup link printed by `migrate`. The link's token is in the
address's fragment, so it never reaches a server log or a `Referer`; the page
`/<lang>/account-setup` (open to visitors, `no-referrer`) removes it from the address bar, checks it
(`POST /api/v1/identity/account-setup/check`) and sets the password (`POST /api/v1/identity/account-setup`,
Keycloak's password policy decides, `422 password-refused` with the policy). Links are kept as
SHA-256 hashes (`account_setup_links`), work once and for 72 hours. Code: `FirstAdministrator`,
`AccountSetupEndpoints`, `KeycloakRealmProvisioner.EnsureFirstAdministratorAsync`. Both endpoints
stay open in activation mode, so the first administrator can sign in and import the license.

## Tests

- API (`src/api/tests`): tokens signed with a test key go through the real token checks (wrong realm, audience, key, tenant claim, expiry); first sign-in; step-up; field rules; role guards; sign-in settings and their Keycloak sync (faked); row-level security on every new table.
- Keycloak extension: `mvn verify`.
- Web: component tests for the account menu, and tests for redirect, CSRF and session-key helpers.
- End-to-end (`tests/e2e/specs/identity.spec.ts`, against `make up`): password sign-in and sign-out; email code in Arabic; unknown address; agent setting up an authenticator app; CSRF on the API proxy; forged callback; axe checks on the new pages.

## Not in A2

- Passkeys (WebAuthn) as a second factor: came with task J3 (see "Passkeys" below).
- UAE PASS (D3, see `uae-pass.md`), Entra ID / LDAP (E7), API keys and OAuth clients (E1), Settings screens for users and roles (B2), demo user switching (D), rate limiting (A5), tenant branding of the Keycloak pages (F1). The Settings screens for users and roles came with B2.

## Passkeys (task J3)

Module 19's "biometric sign-in where the device supports it", through **Keycloak's own WebAuthn support** (product owner decision 15 of 2026-11-26): a passkey signs a person in with the device's fingerprint, face or PIN and, because the device verifies the person, **counts as staff's second factor**.

- **Setting** (`identity_settings.passkeys`, Settings → Sign-in → Passkeys, `identity.manage`, `PUT /identity/settings/passkeys`, audited, applied to the realm in the same transaction; 502 and nothing changed when Keycloak refuses): **Off** (nobody adds or uses passkeys; staff use an authenticator app), **Allowed** (default, also for existing tenants; anyone may add passkeys and sign in with them; staff's second factor is a passkey sign-in or an authenticator app code) or **RequiredForStaff** (staff who sign in with a password or an email code confirm with a passkey, and add one at that sign-in if they have none; authenticator apps no longer count; requesters choose for themselves). UAE PASS sign-ins keep their own second-factor rules (`uae-pass.md`).
- **Realm policy** (`KeycloakAdminClient.SetPasskeysAsync`, by `migrate` and on every change): Keycloak's WebAuthn *passwordless* policy with **user verification required**, discoverable credentials (`webAuthnPolicyPasswordlessResidentKey = "required"`, lower case: Keycloak 26.8.2 passes the stored value to the browser unchanged, and browsers ignore `Required`), ES256 and RS256, the realm's display name as the relying party name, no fixed relying-party id (the host of the sign-in page), one passkey per device, and **passkeys on the sign-in page** (`webAuthnPolicyPasswordlessPasskeysEnabled`: the username form offers "Sign in with a passkey" and the browser's passkey autofill). Keycloak ignores partial updates of this policy, so Zelvo always sends the whole policy. The required action `webauthn-register-passwordless` ("add a passkey") is on while passkeys are offered.
- **Sign-in flow.** Level 1 is unchanged (password or email code in Keycloak's username form, which now also takes a passkey). Level 2, asked for with `acr_values=mfa`, became:

  ```
  zelvo level 2 (CONDITIONAL)
    level of authentication 2 (condition)
    allow access (REQUIRED; level 2 is reached even when the step below is skipped)
    zelvo second factor (CONDITIONAL)
      condition: no webauthn-passwordless credential used in this sign-in (Keycloak's conditional-credential)
      authenticator app code (REQUIRED; DISABLED when required for staff)
      passkey (DISABLED; REQUIRED when required for staff)
  ```

  `migrate` builds it for new realms and replaces the authenticator app step of realms made before J3 once (`EnsureSecondFactorFlowAsync`). The second factor stays one required step, not alternatives, so Keycloak asks staff without one to set it up. Checked against Keycloak 26.8.2 with Playwright's virtual authenticator (user verification on): a passkey sign-in asking for `acr_values=mfa` returned `acr=mfa` with no code; a password sign-in was asked for the authenticator app (Allowed) or the passkey (RequiredForStaff).
- **Account → Security** (`/account/security`): the person's passkeys (`GET /me/passkeys`: setting, whether their roles need a second factor, the passkeys from Keycloak with name and date), **Add a passkey** (the web app's `/auth/login?action=passkey` asks Keycloak for the application-initiated action `kc_action=webauthn-register-passwordless`, with `acr_values=mfa` for staff, and comes back with `?passkey=added|cancelled|error` from `kc_action_status`), **Remove** (`DELETE /me/passkeys/{id}`, only one's own `webauthn-passwordless` credentials, audited `identity.passkey.removed`). Administrators remove every passkey of a person after a lost phone (`DELETE /users/{id}/passkeys`, `users.manage`, audited `identity.passkeys.removed-by-admin`).
- **Addresses.** A passkey belongs to the host it was added on (WebAuthn's relying party): people who use a tenant's custom domain add their passkey there. Settings says so.
- **Theme.** The zelvo login theme words Keycloak's passkey pages in English and formal Arabic ("مفتاح المرور", for the product owner's approval; Keycloak's own Arabic says "مفتاح أمان", security key).
- **Tests.** `PasskeyApiTests` (own passkeys listed and removed only, staff told it is their second factor, Keycloak down, the setting for administrators only and applied with the change, removal by administrators, the realm policy), `RealKeycloakPasskeyTests` (opt-in, `ZELVO_TEST_KEYCLOAK`: the real provisioner against Keycloak with the Zelvo extension, a pre-J3 realm rebuilt, each setting), web tests for Account → Security and the setting.
- **Not in J3:** passkeys as the second factor after a UAE PASS sign-in; recovery codes; a demo seeder (passkeys are made by real devices; demo users sign in through the demo step). Not tried on real phones yet.
