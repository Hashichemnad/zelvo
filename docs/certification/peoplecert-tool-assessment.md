# PeopleCert ITIL 4 tool assessment readiness (module 32, task Q1)

How Zelvo would stand in **PeopleCert's ITIL 4 software assessment** (the scheme AXELOS ran as *ITIL Software Scheme* before PeopleCert took ITIL over). Decision 19 of the Phase 4 plan (built as recommended, still open for the product owner's confirmation): PinkVERIFY first, this assessment next **with the same evidence**, so this document does not repeat the practice tables of `pinkverify.md`; it records what PeopleCert's assessment asks differently and how Zelvo answers it.

**Source of the criteria.** PeopleCert supplies its current assessment criteria to vendors who apply; they are not public. Until the product owner obtains them, the mapping follows the **ITIL 4 practice guides** PeopleCert publishes, whose *capabilities* and *key activities* sections are what tool assessments are built from. When the criteria arrive, each requirement is added below with its PeopleCert reference, linked to the matching row of `pinkverify.md`, and checked again.

**Status**: **Met**, **Partly**, **Gap** as in `pinkverify.md`; gaps are numbered in `gap-list.md`.

## How the assessment differs

| Aspect | What PeopleCert's assessment looks for | Zelvo |
| --- | --- | --- |
| Practices assessed | The vendor chooses the practices; each is assessed against its practice guide | The same practices as PinkVERIFY: incident, service request, problem, change enablement, knowledge, service level, service catalogue, service configuration, IT asset, monitoring and event, continual improvement, service desk (Met or Partly; see `pinkverify.md`) |
| ITIL 4 terminology | The tool's terms and states match ITIL 4 | Met: *change enablement*, *known error*, *workaround*, *service request*, *configuration item*, *continual improvement register* are the screens' own words; Arabic terms follow the approved glossary (GOV-8, `docs/guidelines/arabic-formal-correspondence.md`) |
| Value streams across practices | A request or incident followed across practices end to end | Met: the incident → problem → known error → change → post-incident review → improvement item chain is linked and audited on both sides (demo: the sample outage in each organisation, seeded by `h1-problems`, `h3-changes`, `p1-reviews`, `p2-improvement`) |
| Measurement and reporting practice | Metrics per practice, critical success factors, KPIs | Met for the figures (F2 dashboards, SLA and experience targets, improvement dashboard); Partly for KPIs as configurable targets per practice (targets exist for SLA, happiness and XLAs only; `gap-list.md`, G-11) |
| Guiding principles in the product | "Focus on value", "keep it simple", "optimise and automate" shown in the tool | Met as evidence: proactive services (C5), automation by workflow rules (C3, K1) and scripts (X1), virtual agent (V1, V2), AI triage with people in charge (E5) |
| Governance and audit | Who did what, approvals, segregation of duties | Met: hash-chained audit log; four-eyes rules; the raiser of a change never approves it |
| Accessibility and localisation | Not always assessed | Met: WCAG 2.2 AA in every theme, English and Arabic |

## Practice coverage

| ITIL 4 practice | Status | Evidence | Assessor's walkthrough |
| --- | --- | --- | --- |
| Incident management | Met | `pinkverify.md` § Incident management | Agent in the workspace: a P2 incident from email → triage suggestion → known error workaround → resolve → requester rates it |
| Service request management | Met | § Service request management | Requester: New employee onboarding with approval and tasks; then the same request by chat |
| Problem management | Met | § Problem management | Team lead: accept a problem suggestion, 5 Whys, publish the known error to the portal |
| Change enablement | Met | § Change enablement | Agent raises a high-risk change; the CAB votes; the chair decides; the change runs in its window and is reviewed |
| Knowledge management | Partly | § Knowledge management (G-08) | Agent drafts with AI from a resolved incident; team lead approves |
| Service level management | Partly | § Service level management (G-01) | Executive: SLA compliance and experience dashboards |
| Service catalogue management | Met | § Service catalogue management | Administrator edits a service card; a second publisher approves |
| Service configuration management | Met | § Service configuration management | Administrator: discovery test, the review queue, a server's impact |
| IT asset management | Partly | § IT asset management (G-12 left out) | Administrator: licence shortfall; requester: My assets |
| Monitoring and event management | Met | § Monitoring and event management | Agent: event console, alert group with its incident, maintenance window |
| Continual improvement | Met | § Continual improvement | Team lead: theme → improvement item → change → suggestion implemented |
| Service desk | Met | § Service desk | Requester chats, virtual agent hands over with a summary, agent co-browses |
| Relationship management, supplier management | Gap | § Relationship and supplier management (G-01, G-02) | — |
| Service continuity, availability, information security management | Gap | `gap-list.md` G-03, G-04, G-05 | — |
| Release management, deployment management, capacity and performance management | Gap | Left out unless required (decision 19; G-10, G-13) | — |

## Evidence package for the application

What to send with the application, all produced from the repository and the demo installation:

1. This document and `pinkverify.md` with the criteria rows filled in.
2. The **demo video** (`.github/workflows/demo-video.yml`, English then Arabic) and the **demo walkthrough** (`docs/release-readiness/demo-walkthrough.md`).
3. Screenshots of every theme, mode and language (`docs/screenshots`).
4. The OpenAPI document (`/openapi/v1.json`) and the SDKs (`sdk/`), for the integration questions.
5. The ISO/IEC 20000 evidence pack of the demo (task Q2), for the governance questions.
6. A test installation (`make test-installation`) or the demo for the assessor's own hands-on session, with one account per persona.
