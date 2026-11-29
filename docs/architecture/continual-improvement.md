# Continual improvement (module 25)

Module 25 turns what customers say into improvements the organisation tracks to the end, as ISO/IEC 20000-1 clause 10 asks. Task **P2** builds customer voice themes, the continual improvement register and telling submitters; task **P3** adds experience surveys and experience targets (XLAs). Module 25 is licensed separately (`m25-continual-improvement`, product owner decision 22 of the Phase 3 plan): without it the permissions below do not apply, the endpoints answer 403 `module-not-licensed` and the theme job does nothing.

## Code

| Part | Where |
| --- | --- |
| Entities and configuration | `Zelvo.Data/Improvement/ImprovementEntities.cs`, `ZelvoDbContext.Improvement.cs`; migration `ContinualImprovement` |
| Grouping and naming themes | `Zelvo.Ai/Features/ProblemGroups.cs` (`SimilarIncidentGroups`, shared with H2), `Zelvo.Ai/Features/VoiceThemes.cs` (`VoiceThemeNamer`) |
| Theme detection and the weekly job | `Zelvo.Api/Improvement/VoiceThemeDetection.cs` (`VoiceThemeDetector`, `VoiceThemeJobs`) |
| Theme endpoints and trends | `Zelvo.Api/Improvement/VoiceThemeEndpoints.cs` |
| The register, exports and telling submitters | `Zelvo.Api/Improvement/ImprovementEndpoints.cs` (`ImprovementEndpoints`, `ImprovementOutcomes`) |
| The improvement dashboard (F2) | `Zelvo.Tickets/Reports/ReportBuilder.cs` (`ImprovementAsync`), `ReportDocument.cs`; web `/reports/improvement` |
| The register PDF | `Zelvo.Tickets/Reports/RegisterDocument.cs`, made by the worker through F1's `document_exports` (kind `ImprovementRegister`) |
| Web | `/improvement`, `/improvement/new`, `/improvement/[id]`, `/improvement/themes`, `/improvement/themes/[id]`, `/settings/improvement`; `src/web/src/components/improvement`, `src/web/src/lib/improvement.ts` |
| Demo | `Zelvo.Api/Demo/DemoImprovementSeeder.cs` (`p2-improvement`) |

## Customer voice themes (decision 17)

A theme is a group of **complaints and suggestions** (inquiries are left out) that share a subject the organisation could improve.

1. **Grouped on Zelvo's side.** Every week (`Improvement:Themes:Interval`, 7 days) and on "Look now" (`POST /voice-themes/detect`), the complaints and suggestions sent in the last 30–180 days (setting, 90 by default; anonymised records left out; at most 3,000) are grouped by their English and Arabic word forms with H2's `SimilarIncidentGroups` (word overlap 0.3, +0.05 for the same category, each record in one group), groups of at least the minimum (3–100, 5 by default).
2. **Named by the AI.** Each new group (at most 8 a run, at most 40 records shown) goes through the E4 gateway to the AI feature **`voiceThemes`** (off until set up): records by reference with their type and date, requesters masked. The answer gives a short title and a description **in English and Arabic** (formal Modern Standard Arabic), a confidence (60 % or more is kept) and the records that do not fit, which are left out. A group the AI does not confirm is kept hidden (`NotConfirmed`) and named again only once it has doubled.
3. **Kept.** Themes are stored (`voice_themes`) with their records (`voice_theme_records`, a record is in one theme only). A group mostly made of an open theme's records adds its new records to that theme without an AI call; groups mostly made of a dismissed theme's records are left alone.
4. **Edited by people** (`improvement.manage`): **rename** (English and Arabic; the AI never renames it again), **split** chosen records into a new theme with a title the person gives, **merge** into another open theme (the records move; the theme is kept as `Merged`), **dismiss** with a reason (kept; its records are not grouped again). Every change is audited (`improvement.theme.made`, `.renamed`, `.split`, `.merged`, `.dismissed`, `improvement.themes.requested`); renames are one decision at a time with the theme's row version (If-Match).

**Trends (GOV-3).** `GET /voice-themes/trends` gives the open themes' records month by month and per catalog service (C2), channel and the requester's department (C1 profiles) for a period of up to two years; each theme's page shows its last 12 months. The improvement dashboard of F2 (`/reports/improvement`, `ReportKind.Improvement`) shows the records of open themes over time, per theme, channel, service and department within the reader's report scope (record types they may read, groups they lead), with CSV, Excel and PDF exports and scheduled reports like the other dashboards.

## The continual improvement register (decision 18)

Items (`improvement_items`) are numbered **`CSI-000123`** (prefix in Settings → Improvement, `improvement_number_sequences`, never reused), with a title and description in English and Arabic, a **source** (a theme, suggestions, a complaint, a problem, a post-incident review's action, a survey result, or by hand), an **owner** (a person and/or a group), a **target date**, a **status** and the **benefit expected and achieved** in both languages. Records are linked (`improvement_item_tickets`, at most 200): the suggestions and complaints the item answers, problems and the changes that deliver it. An item made from a theme links the theme's records.

Statuses move only as follows: Proposed → Approved or Rejected; Approved → In progress, Done or Rejected; In progress → Done or Rejected; Done → In progress (reopened); Rejected → Proposed. Rejecting needs a reason. Items past their target date while still to be done are shown as overdue. Changes use the item's row version (If-Match); creating, linking, unlinking and status changes are audited (`improvement.item.*`), field changes through the audit log's change capture.

**Exports** as ISO 20000 evidence: CSV and Excel (`GET /improvement-items/export`, formulas neutralised, the installation's hidden mark) and a branded PDF in English or Arabic (`POST /improvement-items/exports`, landscape A4, right to left in Arabic, dates in the person's calendar and digits, "Powered by Zelvo"), all audited.

## Telling submitters

When an item moves to **Done**, or a **change linked to it closes with the outcome Successful** (H3's post-implementation review), each linked suggestion that is not yet implemented or declined moves to **Implemented** (C6), with the item's benefit achieved as the feedback in the submitter's language (else the item's title), and is resolved if still open (its SLA clocks stop). C6's own notification `suggestion.reviewed` then tells signed-in submitters in their language; anonymous submitters see it with their tracking code. Each suggestion is audited (`improvement.submitter-told`). Complaints are linked for evidence but not changed.

## Permissions

| Permission | Who by default | What |
| --- | --- | --- |
| `improvement.read` | Agents, team leads, executives, tenant administrators | Themes, trends, the register and its exports; a theme's records also need `voice.read` |
| `improvement.manage` | Team leads, tenant administrators | Keep the register, edit themes, "Look now", Settings → Improvement |

Both may be given to integrations. Module 25 must be licensed.

## Data and privacy

Five tables with row-level security. Themes hold only the AI's masked title and description; the register holds no personal data beyond owners and who linked records. Erasure (F5) removes a person's tickets' texts as before; theme and register links to their tickets stay, as numbers.
