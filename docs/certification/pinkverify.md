# PinkVERIFY readiness (module 32, task Q1)

How Zelvo meets the requirements of a **PinkVERIFY** tool assessment for the ITIL 4 practices it covers, where it partly meets them and where there are gaps, with the screens, records, reports and tests that show it and the **demo steps** an assessor would watch. Decision 19 of the Phase 4 plan (built as recommended, still open for the product owner's confirmation): PinkVERIFY first, the PeopleCert tool assessment next with the same evidence (`peoplecert-tool-assessment.md`).

**Source of the criteria.** Pink Elephant supplies the current PinkVERIFY criteria documents to vendors who apply; they are not public. Until the product owner obtains them, each practice below is mapped against the purpose, key activities and the capabilities a tool is expected to support as described in the **published ITIL 4 practice guides** (PeopleCert/AXELOS). When the criteria arrive, each criterion is added to its practice's table with its Pink Elephant reference, and its status is checked again; the structure is made for that.

**Status**: **Met** (the tool does it today, with evidence), **Partly** (the tool does most of it; what is missing is said), **Gap** (not in the tool; the gap list in `gap-list.md` proposes Q3 work or leaving it out).

**Demo installation.** Every demo step runs against `make demo` (two fictional organisations; the government entity in Arabic and the company in English; one user per persona: requester, agent, team lead, executive, administrator; switched from the demo panel). The e2e journeys named under *Tests* run the same steps in CI (`tests/e2e/specs`); API tests are in `src/api/tests/Zelvo.Api.Tests`.

## Practices in scope

| ITIL 4 practice | Zelvo modules and tasks | Overall | Notes |
| --- | --- | --- | --- |
| Incident management | 1 (B1), 5 (B4), 8 (B3), 9 (E5) | Met | Major incidents, swarming through @mentions and groups, known errors on incidents |
| Service request management | 2 (C2, C4, C5), 15 (E8) | Met | Catalog requests with approvals, tasks, fees and bundles |
| Problem management | 16 (H1, H2) | Met | Including problem detection and the known error database |
| Change enablement | 17 (H3, H4, H5) | Met | Standard, normal and emergency changes, CAB, schedule, PIR |
| Knowledge management | 7 (D1) | Partly | No periodic review date on articles |
| Service level management | 8 (B3), 25 (P3) | Partly | SLAs and XLAs are measured; service reviews with customers are not recorded |
| Service catalogue management | 2 (C1, C2) | Met | Versioned service cards with four-eyes approval |
| Service configuration management | 18 (G1, G2) | Met | CMDB with discovery, reconciliation and impact |
| IT asset management | 18 (G3) | Partly | Lifecycle, contracts and licences; no financial depreciation |
| Monitoring and event management | 22 (N1, N2), 14 (E7) | Met | Alert intake, deduplication, grouping, event rules, maintenance windows |
| Continual improvement | 25 (P2), 24 (P1) | Met | ISO/IEC 20000-1 clause 10 register |
| Service desk | 4, 5, 6, 23 (D2, B4, E2, E3, V1, V2) | Met | Assessed by some schemes as a practice of its own |
| Relationship management | 3 (C6), 25 | Partly | Customer voice and surveys; no relationship or review records |
| Supplier management | 18 (G3) | Gap | Contracts exist; no supplier register (Q3 proposal) |
| Availability, service continuity, information security, release, deployment, capacity | — | Gap | See `gap-list.md`; only proposed for Q3 where the chosen assessment requires them |

## Cross-practice requirements

Requirements most schemes ask of every practice, met once for all of them.

| Requirement | Status | Evidence | Demo steps |
| --- | --- | --- | --- |
| Records numbered, never reused, with full history | Met | Per record type and tenant (`INC-`, `REQ-`, `PRB-`, `CHG-`, `KE-`, `CI-`, `CSI-`, `PIR-`, …); field-level history from the append-only, hash-chained audit log; `TicketWorkflowTests`, `AuditLogTests` | Agent: open an incident → History tab shows every change with who and when |
| Audit trail cannot be changed | Met | Database triggers chain each entry; `GET /audit/verification`; `AuditApiTests` | Administrator: API explorer (`/api-explorer`, with an API key) → `GET /api/v1/audit/verification`; there is no screen for it yet, and Q2's evidence pack attaches the result (`gap-list.md`, G-07) |
| Role-based access and segregation of duties | Met | Six personas as data-driven roles, custom roles, field rules; four-eyes rules for articles, services, scripts, changes (the raiser never approves); `AccessControlApiTests`, `IdentityApiTests` | Administrator: Settings → Roles; show an agent cannot publish an article they wrote |
| Configurable without code | Met | Forms (C1), workflow rules (C3, K1), SLAs (B3), categories and routing (B2), custom record types and apps (K2, K3) are data edited in Settings | Administrator: change a routing rule, "Try the rules" |
| Notifications per event and channel | Met | B5 templates in English and Arabic, email, in-app, web push, WhatsApp, SMS, Teams; `NotificationApiTests` | Administrator: Settings → Notifications → preview in Arabic |
| Reporting and dashboards | Met | F2 dashboards (volumes, backlog, SLA, agent performance, happiness, improvement, experience), CSV, Excel, PDF and scheduled reports; `ReportApiTests`, e2e `reports.spec.ts` | Executive: Reports → SLA compliance → export PDF |
| Self-service portal and knowledge for users | Met | D2 search-first portal, My tickets with progress, virtual agent on every channel; e2e `portal.spec.ts` | Requester: home → search "VPN" → article → raise a request |
| Integration between practices | Met | Incidents ↔ problems ↔ known errors ↔ changes ↔ CIs ↔ alerts ↔ reviews ↔ improvement items, each link audited on both sides | Team lead: a problem's timeline shows its incidents, known error and fixing change |
| Integration with other systems | Met | REST API with OpenAPI for every feature, webhooks, SDKs (X2), connectors (E7), the integration library (X3), MCP server (E6); `OpenApiTests`, `WebhookApiTests` | Administrator: Settings → Integrations → API key; open the API explorer |
| Bilingual and accessible | Met | English and Arabic throughout, right to left; WCAG 2.2 AA audit of every page in every theme (`accessibility.spec.ts`, U6 visual regression) | Switch to Arabic from the top bar |

## Incident management

| Capability | Status | Zelvo evidence | Demo steps |
| --- | --- | --- | --- |
| Log incidents from every channel | Met | Portal, staff form, email (E2), chat (E2), WhatsApp, SMS, Teams (E3, J4), monitoring and events (E7, N1), API, MCP (E6); channel recorded | Requester: Report an incident; show an email-raised incident's channel |
| Categorise and prioritise (impact × urgency) | Met | B2 category tree, B1 3 × 3 matrix to P1–P5 editable in Settings → Incidents; AI triage suggestions (E5) accepted or corrected | Agent: change impact and urgency, priority follows |
| Route and assign | Met | B2 ordered assignment rules, round-robin by skill and language, "Route again"; C3 workflow rules | Administrator: Settings → Assignment → Try the rules |
| SLA targets, timers, escalation | Met | B3 response and resolution clocks on business calendars, pause on hold, escalation thresholds and alerts | Agent: incident list filtered "At risk"; live SLA timers in the workspace |
| Major incident procedure | Met | Major flag, bilingual communication timeline to staff and requesters, status page notices (N3), post-incident review (P1) | Team lead: mark major → post update → "Post on the status page" |
| Link to problems, known errors, changes, CIs | Met | Known errors matched on the incident with "Insert into reply" (H1); CIs panel (G1); changes that caused it (H3) | Agent: open an incident with a matching known error, insert the workaround |
| Parent/child and duplicates | Met | Parent/child one level deep; AI duplicate detection (E5) | Agent: link a duplicate as a child |
| Resolve, confirm, close, reopen | Met | Resolution notes, reopen until closed, auto-close after the tenant's period, happiness meter (C6) | Requester: rate a resolved incident |
| Communication with the user | Met | B4 conversation (public replies, internal notes, mentions), email threading, chat, messaging, screen recordings (S1) and co-browse (S2) | Agent: reply; requester answers by email |
| Reporting | Met | F2 volumes, backlog, SLA, agent performance; Q2 evidence section | Executive: Reports → Backlog |

Tests: `IncidentApiTests`, `TicketWorkflowTests`, `SlaEngineTests`, `WorkspaceApiTests`, `AssignmentApiTests`; e2e `incidents.spec.ts`, `workspace-lists.spec.ts`, `sla.spec.ts`.

## Service request management

| Capability | Status | Zelvo evidence | Demo steps |
| --- | --- | --- | --- |
| Request catalogue with request models | Met | C2 service cards (form, documents, steps, fee, delivery days, audience) and C4 fulfilment (group, SLAs, task templates) | Requester: Catalog → New employee onboarding |
| Approvals before fulfilment and sign-off | Met | C3 approval levels (manager, group, role, form answer, amount), email and Teams decisions | Executive: My approvals → approve |
| Fulfilment tasks in sequence or parallel | Met | C4 tasks with groups and targets; My tasks; the request resolves when the last task is done | Agent: My tasks → complete a task |
| Bundles and proactive requests | Met | C5 bundles with held stages; proactive offers from dates, schedules and events | Requester: "Services for you" offer |
| Fees and payment | Met | E8 payment through the customer's gateway, receipts, refunds, reconciliation | Requester: Pay now (sandbox gateway) |
| Requests by conversation | Met | V2 the virtual agent asks the form's questions and raises the request | Requester: portal chat "I need a laptop" |
| Track progress | Met | D2 My tickets with the service's steps | Requester: My tickets |
| Reporting | Met | F2 volumes per record type and service; Q2 evidence section | Executive: Reports → Volumes filtered to requests |

Tests: `CatalogApiTests`, `FulfilmentApiTests`, `WorkflowApiTests`, `BundleProactiveApiTests`, `PaymentApiTests`, `VirtualAgentRequestActionTests`; e2e `catalog.spec.ts`, `workflows.spec.ts`, `payments.spec.ts`.

## Problem management

| Capability | Status | Zelvo evidence | Demo steps |
| --- | --- | --- | --- |
| Problem identification (reactive and proactive) | Met | Raised from one or many incidents (H1); problem detection from similar incidents and trends per category, CI and business service (H2), suggested to problem managers, never raised by itself | Team lead: Problems → Suggestions → accept |
| Problem control: analysis | Met | Stages New → Assessment → Root-cause analysis → Known error → Resolved → Closed; 5 Whys and fishbone with the tenant's categories | Team lead: open the sample problem → Root-cause analysis tab |
| Error control: known errors and workarounds | Met | Known error database (`KE-`), bilingual workarounds, matched on incidents, published to the portal through the four-eyes review | Agent: Known errors → search in Arabic |
| Link to changes that fix the problem | Met | "Raise a change to fix it", the change on the problem's timeline | Team lead: problem → Related → change |
| Resolve linked incidents together | Met | Resolving a problem can resolve its open incidents with the notes | Team lead: resolve the problem with "resolve incidents" |
| Reporting | Met | F2 dashboards include problems; Q2 evidence section | — |

Tests: `ProblemApiTests`, `ProblemDetectionTests`; e2e `problems.spec.ts`.

## Change enablement

| Capability | Status | Zelvo evidence | Demo steps |
| --- | --- | --- | --- |
| Change types and models | Met | Standard (pre-approved templates with tasks), normal and emergency (H3) | Agent: New change from a standard template |
| Risk assessment | Met | Weighted risk questionnaire with thresholds; what-if blast radius and predicted risk from past outcomes (H5) | Agent: answer the questionnaire; open What if |
| Change authorisation | Met | Approval paths per risk on the C3 engine; change advisory board with chair, votes, minutes; emergency board (H4) | Team lead: CAB meeting → vote → chair decides |
| Change schedule and conflicts | Met | Change calendar, conflicts on shared CIs, blackout periods including business services' dependencies | Team lead: Changes → Calendar |
| Implementation, back-out, tasks | Met | Implementation, test and back-out plans; tasks opened at implementation | Agent: start implementation, complete tasks |
| Post-implementation review | Met | Review outcome (successful, with problems, failed, backed out) closes the change | Team lead: review the emergency change |
| Maintenance windows suppress alerts | Met | N2 windows from scheduled changes | Agent: event console shows a suppressed alert |
| Release and deployment linkage | Gap | No release records (`gap-list.md`, G-10) | — |

Tests: `ChangeApiTests`, `ChangeBoardApiTests`, `ChangeWhatIfApiTests`, `MaintenanceWindowTests`; e2e `changes.spec.ts`.

## Knowledge management

| Capability | Status | Zelvo evidence | Demo steps |
| --- | --- | --- | --- |
| Create, review and publish | Met | D1 versions, four-eyes review queue, internal and external visibility | Agent: write an article; team lead approves |
| Use at the point of need | Met | Search-first portal, suggested replies grounded in articles (E5), the virtual agent citing articles, known errors | Requester: portal chat question answered with a cited article |
| Capture from resolution | Met | "Turn this ticket into an article", AI drafts with people masked | Agent: resolved incident → Draft with AI |
| Feedback and usage | Met | "Was this helpful?", views per day | Team lead: article page figures |
| Periodic review and retirement | Partly | Retire and reopen exist; **no review-by date or reminder** (`gap-list.md`, G-08) | — |

Tests: `KnowledgeApiTests`; e2e `knowledge.spec.ts`.

## Service level management

| Capability | Status | Zelvo evidence | Demo steps |
| --- | --- | --- | --- |
| Define service levels | Met | B3 SLA policies per record type, category, customer group; service SLAs on service cards (C4) | Administrator: Settings → SLA policies → tester |
| Measure and report | Met | Clocks, breaches, SLA compliance dashboard against the tenant's target | Executive: Reports → SLA compliance |
| Experience levels (XLAs) | Met | P3 experience targets beside the SLAs; surveys | Executive: Reports → Experience |
| Service reviews with customers | Gap | Not recorded (`gap-list.md`, G-01) | — |
| Agreements as documents | Partly | Targets are data; the signed agreement itself is not attached to a customer group | — |

Tests: `SlaApiTests`, `SlaEngineTests`, `SurveyApiTests`, `ReportApiTests`; e2e `sla.spec.ts`.

## Service catalogue management

| Capability | Status | Zelvo evidence | Demo steps |
| --- | --- | --- | --- |
| Catalogue views per audience | Met | Catalogs per department or audience, access per service (groups, roles, departments, locations, public) | Requester vs. visitor: different services shown |
| Service definitions | Met | Versioned service cards, four-eyes approval, suspend with a message, retire | Administrator: Settings → Catalog → submit a change; another publisher approves |
| Link to configuration and SLAs | Met | Business services in the CMDB (G1), service SLAs (C4), status page components (N3) | — |
| Service portfolio (pipeline, retired) | Partly | Draft, active, suspended, retired states; no investment pipeline (out of scope by decision 19) | — |

Tests: `CatalogApiTests`, `FormApiTests`; e2e `catalog.spec.ts`, `forms.spec.ts`.

## Service configuration management

| Capability | Status | Zelvo evidence | Demo steps |
| --- | --- | --- | --- |
| CI classes and attributes | Met | G1 classes in six families with inherited attributes | Administrator: Settings → CMDB → classes |
| Relationships and impact | Met | Typed relationships, impact traversal to business services and people, map and list views | Agent: a server's Impact tab |
| Discovery and reconciliation | Met | G2 Intune, Entra ID, Azure, AD, vCenter, discovery API; identification rules, precedence, review queue | Administrator: Settings → CMDB → Discovery → Test |
| CIs on records | Met | Incidents, requests, problems, changes, alerts | Agent: incident → Configuration items panel |
| Verification and audit | Partly | Items no longer reported marked, history in the audit log; no formal baseline snapshots (G-09) | — |

Tests: `CmdbApiTests`, `CmdbDiscoveryTests`; e2e `cmdb.spec.ts`.

## IT asset management

| Capability | Status | Zelvo evidence | Demo steps |
| --- | --- | --- | --- |
| Asset lifecycle | Met | G3 requested → … → disposed with allowed moves only | Administrator: Assets → move an asset to In repair |
| Assignment to people | Met | Assigned person, My assets, the requester's assets in the workspace | Requester: My assets |
| Contracts, warranties, licences | Met | Contracts and warranties with expiry alerts; licence compliance against discovered software | Administrator: Assets → Licences → shortfall |
| Labels and scanning | Met | QR and Code 128 label sheets; scan a picture of a label | Agent: Assets → Scan |
| Financial management | Gap | Purchase cost kept, no depreciation (out of scope by decision 19, G-12) | — |

Tests: `AssetApiTests`; e2e covered in the WCAG audit and `remaining-pages.spec.ts`.

## Monitoring and event management

| Capability | Status | Zelvo evidence | Demo steps |
| --- | --- | --- | --- |
| Event intake | Met | Webhooks (Prometheus, Zabbix, Datadog presets), email parsing, events API | — |
| Filter, deduplicate, correlate | Met | Deduplication by key, flapping, grouping by CMDB relationships | Agent: Events → an alert group with two alerts |
| Event rules and responses | Met | Ordered rules: raise or add to an incident, notify, ignore; close on clear | Administrator: Settings → Event rules |
| Maintenance windows | Met | From changes and by hand | Agent: suppressed alert with its change |
| Public communication | Met | N3 status page with suggestions from major incidents and alert groups, subscriptions | Visitor: /status |

Tests: `EventManagementTests`, `MaintenanceWindowTests`, `StatusPageTests`, `StatusSubscriptionTests`; e2e `phase3.spec.ts`.

## Continual improvement

| Capability | Status | Zelvo evidence | Demo steps |
| --- | --- | --- | --- |
| Improvement register | Met | P2 register (`CSI-`) with owners, target dates, benefits, linked records, status workflow; due and overdue notices (M4) | Team lead: Improvement → new item from a theme |
| Sources of improvement | Met | Customer voice themes (AI), suggestions, problems, post-incident reviews, surveys | Team lead: Improvement → Themes |
| Measure benefit | Met | Benefit expected and achieved; continual improvement dashboard | Executive: Reports → Continual improvement |
| Tell those who suggested it | Met | Linked suggestions marked implemented with the benefit | — |

Tests: `ImprovementApiTests`, `ReviewApiTests`; e2e `phase3.spec.ts`.

## Service desk

| Capability | Status | Zelvo evidence | Demo steps |
| --- | --- | --- | --- |
| Omnichannel contact | Met | Portal, email, chat, WhatsApp, SMS, Teams, virtual agent with handover | Requester: chat → "talk to a person" |
| Agent workspace | Met | B4 three-pane workspace, saved views, bulk actions, canned responses, keyboard shortcuts, live updates | Agent: Workspace |
| Assisted support | Met | Screen recording (S1), co-browse with consent (S2), translation (E5) | Agent: Co-browse from an incident |
| Customer feedback | Met | Happiness meter, surveys, complaints | — |

Tests: `ChatChannelTests`, `MessagingChannelTests`, `VirtualAgentChannelTests`, `RecordingApiTests`, `CobrowseApiTests`; e2e `channels.spec.ts`, `phase4.spec.ts`.

## Relationship and supplier management

| Capability | Status | Zelvo evidence | Demo steps |
| --- | --- | --- | --- |
| Customer feedback and complaints | Met | C6 complaints with root cause and confirmation, inquiries, suggestions | — |
| Relationship reviews | Gap | No review records (G-01) | — |
| Supplier register and reviews | Gap | Contracts name a supplier as text only (G-02) | — |

## When the criteria arrive

1. Add each Pink Elephant criterion as a row under its practice, with its reference.
2. Set its status from the evidence above; anything new becomes a row of `gap-list.md` with a proposal.
3. The product owner approves which gaps Q3 builds; the rest are recorded as left out with the reason.
4. Rehearse the demo steps on `make demo` in both languages; the e2e journeys named here keep them working.
