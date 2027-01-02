# Multi-client (MSP) mode (module 30)

Module 30 (`m30-multi-client`, `LicensedModules.Phase4`) lets a managed service provider serve several clients from one Zelvo. A **client** is an organisation inside the provider's tenant: one realm and one sign-in for the provider's staff, and a second partition, enforced by PostgreSQL row-level security, between the clients (Phase 4 plan, decisions 1 to 8, built as recommended and still open for the product owner's confirmation). A client whose rules need full separation stays a tenant of its own (`add-tenant.sh`), without the shared console.

Organisations that serve no clients notice nothing: client mode is **off by default**, no chip, switcher or menu entry appears, and every record has a null client.

## Client mode and clients (task T1)

- **Settings → Organisation → Client mode** (`/settings/client-mode`, `clients.manage`, tenant administrators, never integrations; setting `clients.mode`, audited). It cannot be turned off while there are clients (409 `clients-exist`).
- **Service desk → Clients** (`/clients`): key (never changes), bilingual name, email domains, active. The license names the most active clients (`maxClients`, 10 by default, `zelvo-sign issue --max-clients`; 409 `client-limit`), shown under Settings → License. A client with people or records is stopped, not deleted (409 `client-in-use`); people of a client that is not active cannot use Zelvo.
- **Settings → People and access → Client access** (`PUT /clients/{id}/access`): the groups that serve a client, whose members see its records and which get its tickets, and people by name. Holders of `clients.all` (tenant administrators, executives) serve every client.
- **People**: a requester belongs to one client (moved on the Users page, or placed by the email domain at the first sign-in, by email, chat or directory sync). Moving a person moves nothing they already raised. People with a staff role are never a client's (409 `person-is-staff`).

## The partition

Every connection sets three PostgreSQL settings (`TenantConnectionInterceptor`), read by the restrictive policy `client_isolation` next to A1's `tenant_isolation`:

| Setting | Values | Meaning |
| --- | --- | --- |
| `zelvo.client_scope` | `all`; empty; `id,id…`; `only:id…` | Every client; the organisation's own records only; the own records and the listed clients' (staff); the listed clients' only (a client's people) |
| `zelvo.client_focus` | empty; `own`; a client's id | Narrows what the scope allows to one client: the switcher and a list's filter |

The scope comes from who the caller is (`CurrentUserMiddleware`, `ClientAccessRules`), never from the request; the focus comes from the request and can only narrow. A connection without a scope sees no client's records. Four kinds of policy (`Migrations/ClientMode.Isolation.cs`):

- **Records** (tickets, configuration items, chats, alert groups, sources, connectors, mailboxes…): the client's own staff scope decides.
- **Through** (comments, attachments, tasks, SLA clocks, recordings, co-browse sessions and their relayed pages…): the record they belong to decides.
- **Shared** (people, SLA policies, calendars, departments, locations, chat widgets, form bindings, privacy notices…): the organisation's own rows are readable in every scope, a client's only by those who serve it.
- **Offered** (catalogs, services, articles): the organisation's own, also offered to every client or to chosen ones (`offered_to`).

`ClientPartition.WithoutClient` lists every tenant-owned table without a client policy with its reason; `ClientModeTests.Every_tenant_owned_table_is_in_the_client_partition_or_listed_as_shared` fails for a table in neither, so a new table has to choose.

**Whose a new record is** (`ClientSaveRules`, checked at each save, and the trigger `zelvo_fill_client`): its parent's; a ticket's requester's; what is made from one client's records (a problem from its incidents, a change on its items, a review, a maintenance window) that client's (`ClientAccessRules.FollowAsync`); else the client the request names (`?client=` on a POST). A ticket never changes client. A group or person who does not serve a ticket's client cannot get it (422 `not-serving-client`), and routing passes over such groups.

**Recordings and co-browse** (module 31) follow the ticket or chat they belong to: a screen recording is an attachment of the ticket, and a co-browse session, its relayed page and its code are visible only to staff who serve the requester's client. An agent of another client who types a valid code is told it is unknown.

**Runbooks** (module 29) are set up by the organisation for all its clients; a run, its steps and the AI's suggestions belong to the client of their incident, alert group and configuration item. A run never mixes two clients, never calls another client's connector, its scripts see only that client, and its standard change and approvals are the client's. Details: `runbooks.md`, "Clients".

**Everywhere else**: search documents carry the client and queries filter on it; live updates, notifications, webhooks, exports, scheduled reports, AI jobs, the MCP server, the virtual agent, problem detection and voice themes work client by client or within the reader's scope; audit entries record the client (`audit_events.client_id`); integrations and webhooks name the clients they work for (own records only by default). Permissions that reveal credentials or logs of every client apply only to people who serve every client (`ClientAccessRules.NeedAllClients`).

## Each client's own portal and administrator (task T2)

**What a client may have of its own** (decision 3). Until it does, the provider's applies:

| What | Where it is set | Kept in |
| --- | --- | --- |
| Web address | The client's page, or Settings → Branding | `tenant_domains.client_id`; F1's DNS check and certificates, host unique in the installation |
| Name, logos, colours, theme, app icon | Settings → Branding, "Whose settings" (`?client=`) | `client_brandings` with a draft and a published look; images by client. "Powered by Zelvo" always |
| Notification wording | Settings → Notifications, "Whose settings" | `client_notification_templates` |
| Privacy notice | Settings → Privacy, "Whose settings" | `privacy_notices.client_id`; accepted by its people and its portal's visitors |
| SLA policies, calendars, forms, catalogs, services, articles, chat widgets, status page components | Their own screens, through the client chip (T1) | `client_id`, `offered_to` |
| Directory sign-in (Entra ID, AD/LDAP) | Settings → Connectors, a connector given to the client | `connectors.client_id`; Keycloak identity provider `entra-<key>`, federation `zelvo-ldap-<key>` |

**Which client a visitor's page is for.** The web app asks `GET /platform/hosts/{host}` for the tenant and the client of its address and sends the client as `X-Zelvo-Client`. The header can only narrow: it gives a visitor `ClientScope.Only(client)`, and a signed-in person's scope still comes from who they are. An unknown client gets the provider's look, never an error that says which clients exist. Emails, PDFs, the installed app and the status page follow the client of the person or record. The Keycloak sign-in pages are one look per realm, the provider's.

**Sign-in** (decision 4). On a client's address, "Sign in" goes to that client's directory when it has one. A person who signs in for the first time belongs to the client of the directory they came through, else of their email domain, else of the address. Staff sign in at the provider's own address. UAE PASS stays one per tenant.

**The client administrator** (`client-admin`, a built-in role for people of a client only) has `users.read`, `users.manage`, `approvals.read`, `reports.read`, `reports.all` and `statuspage.manage`, all within their client:

- *People*: they add and change their client's people and give the roles requester, approver and client administrator (`GET /users/assignable-roles`). The provider's staff and other clients' people do not exist for them.
- *Reports*: overview, volumes, backlog, SLA, happiness and experience of their client. No dashboard about staff (403).
- *Status page*: their client's components and notices; the page's settings stay the provider's.
- *Home*: the client's open and resolved tickets, SLA, happiness, approvals and people.

**Onboarding** on the client's page: web address, own settings, a department template (`POST /setup/templates/{key}/apply?client=`: its groups serve only this client), and the first administrator (`POST /clients/{id}/administrators`), who gets M2's one-time setup link, shown once.

**Offboarding**:

1. *Stop serving*: the client is made inactive and its people can no longer use Zelvo (403 `client-inactive`).
2. *Download its data* (`POST /clients/{id}/export`, `clients.manage`, audited): a ZIP, `zelvo-client-data/1`, with `client.json`, one JSON file per table and the client's clean files. Internal notes and their files, credentials, tokens and hashes are left out.
3. *Erase* (`POST /clients/{id}/erase`, only while inactive and with the key typed again): every row of the client in one transaction, children first (`ClientPartition.HangsOn`), then its people's Keycloak users, its directory sign-in and its search documents. The audit log stays unchanged as the legal record.

## Time and client reports (task T3)

Hours only: Zelvo keeps no prices, invoices or payments for clients (decision 8 of the Phase 4 plan, built as recommended).

- **Time entries** (`time_entries`) on a ticket of any record type or one of its tasks: person, day, 1 to 1,440 minutes, kind of work, billable or not, and a note for staff. They belong to the client of their ticket in the database (`EnableClientThrough`). People change their own for a number of days (Settings → Time tracking, 7 by default); after that the team leads of their groups correct them (409 `time-locked`). Everyone sees their own, team leads their groups', holders of `reports.all` everyone's; on a ticket, all who may read it and hold `time.log`. Requesters never see them. Every change is audited.
- **Timer** (`time_timers`): one per person, kept on the server, so it goes on when the page is closed. Stopping it logs an entry; the person may shorten it, not lengthen it.
- **Kinds of work** (tenant setting `time.settings`): up to 30, bilingual, billable or not by default; saved ones are turned off, not removed.
- **Contracted hours** (`client_contracts`, optional): hours a month from a month on, with a bilingual note on what applies beyond them. Earlier months' reports stay as they were.
- **Client service report** (`ReportKind.Billing`): one client and calendar month in the organisation's time zone: tickets by record type, priority and channel, time (billable and not, by kind of work, team and person), contracted hours used, and SLA results per priority. CSV, Excel, PDF in the client's look, and monthly schedules. The client's own people get it without names of staff.
- **Dashboards** take `client=`: a client's id or `own`. Scheduled reports keep a client; a client's people receive only their own client's.
- An audit entry of a read narrowed with `?client=` is recorded as being about that client, unless its record belongs to another.

Permissions, all in module 30: `time.log` (agents, team leads, administrators; people only) and `billing.read` (administrators, executives, client administrators; also integrations that serve the client, for the organisation's own billing system). Contracts need `clients.manage`, the settings `settings.manage`.

## API

- `X-Zelvo-Client: <id>`: the client whose portal a visitor is on (400 `client-invalid` when it is not an id).
- `?client=` on `/settings/branding…`, `/notifications/settings`, `/notifications/templates…` and `/privacy/notices…`: a client's own instead of the organisation's.
- `POST /clients/{id}/administrators`, `/export`, `/erase`.
- `GET`, `POST /time-entries`; `PATCH`, `DELETE /time-entries/{id}` (If-Match); `GET /tickets/{id}/time`; `GET`, `POST`, `DELETE /me/timer`; `POST /me/timer/stop`; `GET`, `PUT /settings/time`.
- `GET /clients/{id}/contracts`; `PUT`, `DELETE /clients/{id}/contracts/{yyyy-MM}`; `GET /clients/{id}/billing?month=`; `GET /reports/billing?client=&from=`, `/table`, `/exports`.

- `GET`/`PUT /settings/client-mode`; `GET`, `POST /clients`; `GET`, `PATCH`, `DELETE /clients/{id}`; `PUT /clients/{id}/access`.
- `GET /client-assignments/{kind}?ids=`: whose each record is. `PUT /client-assignments/{kind}/{id}`: gives a person, source, setting, item, catalog, service or article to a client, offers it, or says which clients an integration works for; needs the kind's own manage permission.
- `?client=<id>` or `?client=own` on any `GET` narrows its records; on a `POST` it names the client a new record is for (404 `client-not-found`).
- `GET /me` lists the clients a member of staff serves (`clients`) and a client person's `clientId`.
- `GET /groups?servesClient=<id>`.

A record of a client the caller does not serve does not exist: 404, never 403.

## Web

- **Client switcher** in the top bar (in the drawer on phones): all clients, our own records, or one client. The choice is the session cookie `zelvo-client`, cleared at sign-out, and shown in the breadcrumbs. `withClient` (`src/web/src/lib/clients.ts`) puts it on lists and new records in one place, `apiFetch`, for server-rendered pages and the browser's calls alike. Addresses that name a record are left alone, so a link to another client's record still opens; the person's own pages, the portal and organisation-wide settings do not follow it.
- **Client filter** in every staff list's filter panel; it wins over the switcher for that list and is kept by sorting and paging.
- **Client chip** (`ClientChip`) on every record page and list row, and on sources and settings; for people who manage that kind it opens the choice of client. The chips of a page are asked for together.
- **Time** (task T3), only in an organisation that serves clients: a timer beside the work panel, a *Time* tab and a total among the chips on staff incident (also in the workspace), request, problem, change, customer voice and custom record pages (`components/time`, loaded by `loadRecordTime`); the page `/time`; the client service report at `/reports/billing`; the client filter on every dashboard; contracted hours on the client's page; Settings → Time tracking.

## Tests

`ClientIsolationTests` fills a client with one record of every kind (including a recording and a running co-browse session), then calls every documented read and write as an agent, a role with every permission, a requester and an integration of another client and a visitor: no answer may hold the client's data and no write may change its rows. `ClientModeTests` covers client mode, the license's limit, access, the switcher, routing, and recordings and co-browse by hand, also straight in the database. `ClientExperienceTests` covers T2: a client's look, wording, notice and address with the provider's as the fallback, what a client administrator may and may not do, directories per client, onboarding, and the export and erasure of a client while another client and the organisation keep everything. `ClientTimeTests` covers T3; `time.test.tsx` its screens.

## Demo

`demo-msp` (Falcon Managed Services, fictional) serves the Palm Family Clinic, whose people work in Arabic, and Marina Logistics, in English. Each has its own look, wording, SLA policy, administrator and requester, and three months of tickets; the provider's article is offered to both (`DemoClientsSeeder`). `DemoTimeSeeder` adds three months of time, a contract each (the logistics company's runs over) and the clinic's monthly report.

## Not built

The Keycloak sign-in page in a client's look, and choosing a directory by work email before sign-in on the provider's own address. Time is shown on a tab of its own rather than in the History tab the plan names, because it can be changed there.
