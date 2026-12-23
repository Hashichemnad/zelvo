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

**Everywhere else**: search documents carry the client and queries filter on it; live updates, notifications, webhooks, exports, scheduled reports, AI jobs, the MCP server, the virtual agent, problem detection and voice themes work client by client or within the reader's scope; audit entries record the client (`audit_events.client_id`); integrations and webhooks name the clients they work for (own records only by default). Permissions that reveal credentials or logs of every client apply only to people who serve every client (`ClientAccessRules.NeedAllClients`).

## API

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

## Tests

`ClientIsolationTests` fills a client with one record of every kind (including a recording and a running co-browse session), then calls every documented read and write as an agent, a role with every permission, a requester and an integration of another client and a visitor: no answer may hold the client's data and no write may change its rows. `ClientModeTests` covers client mode, the license's limit, access, the switcher, routing, and recordings and co-browse by hand, also straight in the database.
