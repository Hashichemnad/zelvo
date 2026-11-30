# Public status page (module 26)

Task N3 builds the public status page and the portal's outage notice; task N4 adds subscriptions and the static copy for installations that cannot be reached from the internet. Module 26 is licensed separately as `m26-status-page` (decision 22 of the Phase 3 plan): without it the endpoints below answer 403 `module-not-licensed`, the status job does nothing and the portal shows no outage notice.

Decisions 5 to 9 of the Phase 3 plan were built as recommended and are still open in the plan for the product owner's confirmation.

## Components (task N3, decision 7)

A **component** (`status_components`, row-level security) is a G1 business service or application marked for the page: once per configuration item, at most 100 per tenant, with a public name, description and group in English and Arabic and its place. Other classes are refused (400). Administrators and team leads (`statuspage.manage`, new; module 26) add, change and remove them in **Settings → Status page**, which also holds:

- **Show the public status page** (`statuspage.settings.enabled`, off by default): while off, `GET /public/status` answers 404 `status-page-off`, the portal's notice is empty and the job skips the tenant.
- **Publish Zelvo's suggested statuses automatically** (off by default, decision 7).
- **The page's own host** (decision 6): one of the tenant's verified custom domains (F1). On that host the portal's home redirects to `/{lang}/status`, so `status.example.ae` shows the status page at its root. Any other host is refused (400).

Each component has a **published status** (Operational, Degraded, PartialOutage, MajorOutage, Maintenance) that visitors see, changed by a person (`PUT /status-page/components/{id}/status`, If-Match, audited `statuspage.status-published`), by a status incident (below) or by automatic publishing.

### Suggestions

Zelvo **suggests** a status from what it knows (`StatusPageCore.SuggestAsync`):

- each **open major incident** (B1) touches the components whose configuration item is one of the incident's items or is reached from them by G1's impact traversal (ten steps): P1 suggests a major outage, P2 a partial outage, others degraded;
- each **maintenance notice in progress** suggests Maintenance;
- task N4 adds **N1's alert groups**.

The worst suggestion wins. The status job (`StatusPageJobs`, in the API every minute for tenants with components, `zelvo_status_page_tenants()`, advisory lock per tenant, system actor) and "Look for suggestions now" (`POST /status-page/refresh`) store a suggestion that differs from the published status; a person **publishes** or **dismisses** it (`POST /status-page/components/{id}/suggestion`, audited `statuspage.suggestion-accepted` and `-dismissed`). A dismissed suggestion is not made again until Zelvo's suggestion changes. With automatic publishing on, Zelvo publishes the suggestion itself.

## Status incidents and maintenance notices

A **status incident** or **maintenance notice** (`status_incidents`, `status_incident_updates`; row-level security) has a public title and updates in English and Arabic, its components and the status it gives them while open:

- incidents move through Investigating, Identified, Monitoring and Resolved, with an impact of Degraded, PartialOutage or MajorOutage;
- maintenance is Scheduled with a planned start and end (at most 31 days), InProgress and Completed; the job starts it and completes it at the planned times with an update in both languages.

While a notice is in force (an open incident, or maintenance in progress) its components show the worst impact of the notices in force on them; when it ends they go back to the other notices' status or Operational (`StatusPageCore.FollowNoticesAsync`). Staff post them on the **Status page** screen (`/status-page`, header link), by hand or **from a major incident** (`ticketId`, and the "Post this incident on the status page" link on the staff incident page): its components default to those the incident's items touch. **B1's requesters' updates** can be posted to the page too: "Also post this update on the status page" on the major-incident timeline (`statusPage: true` on `POST /incidents/{id}/updates`, for holders of `statuspage.manage`) adds the update to the incident's open status incidents. Notices hold no personal data: they are written by staff for the public, and the page never shows who posted them.

## The public page (decision 6)

`/{lang}/status` is open to visitors on the tenant's hosts and custom domains, in the tenant's branding and both languages, right to left in Arabic. It shows the overall status, each component's status by group with a 90-day history bar (described in words for screen readers, never by colour alone), incidents and maintenance under way, planned maintenance and the notices of the last 90 days with their updates. Dates follow the visitor's calendar and digits; `?calendar=hijri` or `gregorian` changes the calendar for the visit (LANG-8).

- `GET /api/v1/public/status`: the summary as JSON, without personal data, kept 30 seconds per tenant (`StatusPageCache`, forgotten at once by changes made in Zelvo) and served with `Cache-Control: public, max-age=30`. The web app serves it as `/status.json`.
- `GET /api/v1/public/status/feed?lang=en|ar`: an Atom feed of the updates of the last 90 days (at most 50 entries), linking to the page's own host or the installation's address. The web app serves it as `/status.atom?lang=…`, announced in the page's head.

The installation's technical status (task D2) moved to `/{lang}/system-status`, for holders of `settings.manage` or `installation.manage`.

## The portal's outage notice (decision 9)

`GET /api/v1/portal/outages` (open to visitors; empty while the page is off) lists open status incidents and maintenance in progress: all of them, or those matching a **category** (the outage's major incident is in it, above it or below it), a **catalog service's categories** or a **configuration item** (one of the outage's components, an item of its major incident or one its fault reaches). The portal's home shows them, Report an incident narrows them by the category chosen, and the **virtual agent** (E5) names them in the chat's language before it answers a new chat.

Signed-in people say **"I am affected too"** (`POST /portal/outages/{id}/affected`): they join the outage's open major incident as a **child incident** (B1) with its group, category, impact and urgency, without routing or a new AI triage or duplicate check (the AI job interceptor skips children), so they receive its updates. The major incident's row is locked while the child is made, so a person joins once; asking again answers their incident (200). The requester of the major incident itself is answered with it. Visitors are asked to sign in (task N4 offers them a subscription). Audited `statuspage.affected-too`.

## Demo

Seeder `n3-status-page`: the page on in each organisation, its business services as components with Arabic names, the H1 outage as an earlier status incident resolved three days ago, a planned maintenance next week, and the suggestion the open major incident makes.

## Tests

`StatusPageTests` (suggestions, publishing, dismissing, automatic publishing, notices, the public summary and feed without personal data, maintenance times, B1 updates, the portal's outages and "I am affected too", access), `DemoModeTests`, `LicenseApiTests`; web `status-page.test.tsx`; e2e `demo.spec.ts` (the public page and feed) and the WCAG audit (`/status`, `/status-page`, `/settings/status-page`, `/system-status`).
