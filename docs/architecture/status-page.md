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
- **N1's open alert groups** on an item (task N4): critical ones suggest a partial outage of the components their root item reaches, high ones degraded; ignored and suppressed groups count for nothing.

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

Signed-in people say **"I am affected too"** (`POST /portal/outages/{id}/affected`): they join the outage's open major incident as a **child incident** (B1) with its group, category, impact and urgency, without routing or a new AI triage or duplicate check (the AI job interceptor skips children), so they receive its updates. The major incident's row is locked while the child is made, so a person joins once; asking again answers their incident (200). The requester of the major incident itself is answered with it. Visitors are asked to sign in, or offered a subscription (task N4). Audited `statuspage.affected-too`.

## Subscriptions (task N4, decision 8)

Visitors and signed-in people **subscribe** on the public page (`POST /public/status/subscriptions`, open to visitors) to all components or chosen ones, in English or Arabic:

- by **email**: a confirmation link (24 hours, only the SHA-256 of its token kept);
- by **SMS** or **WhatsApp** when the tenant has the E3 channel: a six-digit code (15 minutes, five tries, kept as a hash with the subscription's id);
- visitors accept the published privacy notice first (F5; the acceptance is recorded in the consent history as `StatusSubscription`), signed-in people may leave their own email out.

`status_subscribers` (row-level security) holds the channel, the address (lower-case email or E.164 number, masked in the audit log), the language, the components, the state (Pending, Active) and the notice accepted. Asking again for a confirmed address changes nothing and answers alike, so the answer does not tell whether an address subscribed. Requests are **rate limited** per client address (10 an hour) and per address or number (3 confirmation messages an hour), and confirming and unsubscribing per client address. `POST …/confirm` takes the link's token or the subscription and its code (404 alike for wrong ones); `POST …/unsubscribe` takes the token every message carries (**one click, no sign-in**, 204 whether or not it was known) and deletes the subscriber; the web pages `/{lang}/status/confirm` and `/{lang}/status/unsubscribe` do it with one button, without a referrer. Subscribers are kept until they unsubscribe or, when Settings → Privacy sets a period for unused accounts, until that period after confirming (the status job removes them; unconfirmed ones after 7 days); they are in F5's **copy of the person's data** (by account, email or phone) and **removed by erasure**. Staff see only counts per channel (`GET /status-page/subscribers`), never addresses.

Each update of a status incident or maintenance notice (by staff, from B1's timeline or by the job) is queued for the active subscribers who follow one of its components (`status_deliveries`). The worker's **`StatusDeliveryJob`** (Zelvo.Notifications; `zelvo_status_delivery_tenants()`, leases) sends them in the subscriber's language: **emails** through B5's sender with the tenant's letterhead, sender domain and DKIM, retried like notification emails; **SMS and WhatsApp** handed to E3's channel messages, which send them with their own retries; WhatsApp needs the Meta-approved template mapped to `status.confirm` or `status.update` (or the default template) in Settings → Messaging, else the delivery fails as `no-template`. Every message carries the unsubscribe link; confirmation codes and tokens are cleared once sent. Deliveries are kept 30 days.

## The static copy for installations without internet (task N4, decision 5)

When the operator sets `StatusPage:Snapshot` (hardened Compose `ZELVO_STATUS_SNAPSHOT_*`, Helm `statusPage.snapshot`), the API's status job publishes a **static copy** of each tenant's page outward, so the outside world reads it from there while Zelvo stays unreachable: `index.html` (the tenant's default language), `en/index.html` and `ar/index.html` (plain HTML with its own styles, right to left in Arabic, no scripts, every value encoded), `feed-en.atom`, `feed-ar.atom` and `status.json`, made from the public summary, so without personal data. Targets:

- **S3**: an S3-compatible bucket through AWSSDK.S3 (F6), key prefix `status/{tenant}/` by default;
- **Http**: an HTTPS `PUT` of each file below an address (`{tenant}` becomes the tenant's slug) with an optional bearer token, for example a web server in the DMZ.

Both go through the outgoing-request policy (`StatusPage:AllowedPrivateNetworks`, `StatusPage:AllowInsecureHttp`; HTTPS only, no redirects, internal networks only when listed). The copy is published within a minute of every change (its SHA-256 differs) and every 5 minutes; the outcome is kept in `status_snapshots`. The copy links "Subscribe" to the portal only when `StatusPage:Snapshot:SubscribeUrl` names the portal's public address; otherwise subscriptions are made in the portal by people who can reach it. Publishing runs in the API's status job, where the summary is made, rather than in the worker as the plan put it (for the product owner).

## Demo

Seeder `n3-status-page`: the page on in each organisation, its business services as components with Arabic names, the H1 outage as an earlier status incident resolved three days ago, a planned maintenance next week, and the suggestion the open major incident makes.

## Tests (N4)

`StatusSubscriptionTests` (email and SMS subscriptions with confirmation, updates by followed component, unsubscribing, the copy of data and erasure, the static copy and its target, encoding, alert group suggestions). Rate limits need Valkey, which the API tests do not start (they fail open).

## Tests

`StatusPageTests` (suggestions, publishing, dismissing, automatic publishing, notices, the public summary and feed without personal data, maintenance times, B1 updates, the portal's outages and "I am affected too", access), `DemoModeTests`, `LicenseApiTests`; web `status-page.test.tsx`; e2e `demo.spec.ts` (the public page and feed) and the WCAG audit (`/status`, `/status-page`, `/settings/status-page`, `/system-status`).
