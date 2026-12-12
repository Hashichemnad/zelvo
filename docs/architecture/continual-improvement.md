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
| Demo | `Zelvo.Api/Demo/DemoImprovementSeeder.cs` (`p2-improvement`), `DemoSurveysSeeder.cs` (`p3-surveys`) |
| Surveys (P3) | `Zelvo.Data/Improvement/SurveyEntities.cs`, migration `SurveysExperienceTargets`; `Zelvo.Api/Improvement/SurveyEndpoints.cs`, `SurveyJobs.cs` (`SurveySender`, `SurveyJobs`, `SurveyResultsBuilder`) |
| Experience targets (P3) | `Zelvo.Api/Improvement/ExperienceTargetEndpoints.cs`; figures in `Zelvo.Tickets/Reports/ReportBuilder.Experience.cs` |
| Survey scales (P3) | `FieldType.Score` (0–10) and `FieldType.Effort` (1–5) in `Zelvo.Tickets/Forms`, the web form engine and renderer; `forms.kind` Survey |
| Web (P3) | `/surveys`, `/surveys/[id]`, `/settings/surveys`, `/settings/surveys/[id]`, `/settings/experience-targets`, `/reports/experience`; `src/web/src/components/surveys`, `src/web/src/lib/surveys.ts` |

## Customer voice themes (decision 17)

A theme is a group of **complaints and suggestions** (inquiries are left out) that share a subject the organisation could improve.

1. **Grouped on Zelvo's side.** Every week (`Improvement:Themes:Interval`, 7 days) and on "Look now" (`POST /voice-themes/detect`), the complaints and suggestions sent in the last 30–180 days (setting, 90 by default; anonymised records left out; at most 3,000) are grouped by their English and Arabic word forms with H2's `SimilarIncidentGroups` (word overlap 0.3, +0.05 for the same category, each record in one group), groups of at least the minimum (3–100, 5 by default).
2. **Named by the AI.** Each new group (at most 8 a run, at most 40 records shown) goes through the E4 gateway to the AI feature **`voiceThemes`** (off until set up): records by reference with their type and date, requesters masked. The answer gives a short title and a description **in English and Arabic** (formal Modern Standard Arabic), a confidence (60 % or more is kept) and the records that do not fit, which are left out. A group the AI does not confirm is kept hidden (`NotConfirmed`) and named again only once it has doubled.
3. **Kept.** Themes are stored (`voice_themes`) with their records (`voice_theme_records`, a record is in one theme only). A group mostly made of an open theme's records adds its new records to that theme without an AI call; groups mostly made of a dismissed theme's records are left alone.
4. **Edited by people** (`improvement.manage`): **rename** (English and Arabic; the AI never renames it again), **split** chosen records into a new theme with a title the person gives, **merge** into another open theme (the records move; the theme is kept as `Merged`), **dismiss** with a reason (kept; its records are not grouped again). Every change is audited (`improvement.theme.made`, `.renamed`, `.split`, `.merged`, `.dismissed`, `improvement.themes.requested`); renames are one decision at a time with the theme's row version (If-Match).

**Trends (GOV-3).** `GET /voice-themes/trends` gives the open themes' records month by month and per catalog service (C2), channel and the requester's department (C1 profiles) for a period of up to two years; each theme's page shows its last 12 months. The improvement dashboard of F2 (`/reports/improvement`, `ReportKind.Improvement`) shows the records of open themes over time, per theme, channel, service and department within the reader's report scope (record types they may read, groups they lead), with CSV, Excel and PDF exports and scheduled reports like the other dashboards.

## The continual improvement register (decision 18)

Items (`improvement_items`) are numbered **`CSI-000123`** (prefix in Settings → Improvement, `improvement_number_sequences`, never reused), with a title and description in English and Arabic, a **source** (a theme, suggestions, a complaint, a problem, a post-incident review's action, a survey result, or by hand), an **owner** (a person and/or a group), a **target date**, a **status** and the **benefit expected and achieved** in both languages. Records are linked (`improvement_item_tickets`, at most 200): the suggestions and complaints the item answers, problems and the changes that deliver it. An item made from a theme links the theme's records.

Statuses move only as follows: Proposed → Approved or Rejected; Approved → In progress, Done or Rejected; In progress → Done or Rejected; Done → In progress (reopened); Rejected → Proposed. Rejecting needs a reason. Items past their target date while still to be done are shown as overdue. **Owners are told** (task M4, decision 22 of the Phase 3 plan as recommended): the hourly `ImprovementJobs` (API, tenants from `zelvo_improvement_job_tenants()`, an advisory lock per tenant, module 25) sends **`improvement.due`** once per target date when an item still to be done is due within 7 days and **`improvement.overdue`** once when its date has passed (an item first seen late gets only the second), to the owner, else the owner group's team leads (never its other members), in the app and by email in English and formal Arabic with the item's number, title and target date; a new target date is told again (`improvement_items.due_alerted_for`, `overdue_alerted_for`, migration `ImprovementDueAlerts`); audited `improvement.item.due-alerted` and `improvement.item.overdue-alerted`. Changes use the item's row version (If-Match); creating, linking, unlinking and status changes are audited (`improvement.item.*`), field changes through the audit log's change capture.

**Exports** as ISO 20000 evidence: CSV and Excel (`GET /improvement-items/export`, formulas neutralised, the installation's hidden mark) and a branded PDF in English or Arabic (`POST /improvement-items/exports`, landscape A4, right to left in Arabic, dates in the person's calendar and digits, "Powered by Zelvo"), all audited.

## Telling submitters

When an item moves to **Done**, or a **change linked to it closes with the outcome Successful** (H3's post-implementation review), each linked suggestion that is not yet implemented or declined moves to **Implemented** (C6), with the item's benefit achieved as the feedback in the submitter's language (else the item's title), and is resolved if still open (its SLA clocks stop). C6's own notification `suggestion.reviewed` then tells signed-in submitters in their language; anonymous submitters see it with their tracking code. Each suggestion is audited (`improvement.submitter-told`). Complaints are linked for evidence but not changed.

## Experience surveys (task P3, decision 19)

**Built with C1's form builder**, not a second builder: a form of the new kind **Survey** (`forms.kind`, chosen when the form is made in Settings → Forms; never bound to record types or used by services) with any of Text, Number, Date, Dropdown, Checkbox, Radio, Rich text and the two new survey scales, **Score** (a whole number 0–10) and **Effort** (1–5, 1 very easy), checked by the same form engine in C# and TypeScript (shared cases in `tests/shared/form-cases.json`), shown as a row of radio buttons with both ends written out.

A **survey** (`surveys`, Settings → Surveys, `surveys.manage`) names its published survey form, a bilingual name and introduction, which question is the **score** and which the **effort**, how many days an invitation can be answered (1–60, 14), and whether answers are **anonymous**. It is sent:

- **after resolution**: a share (1–100 %) of the tickets resolved since it started, of chosen record types, catalog services and groups, to their requester; the sample is a fixed hash of the ticket and the survey, so the same share is taken whatever the order;
- **to an audience**: everyone active in chosen groups, roles, departments or customer groups (B3 membership by name or email domain), **once or every N days, weeks or months** from a start time.

**At most one survey per person per period** (Settings → Surveys, 30 days by default), never the anonymous account or erased people. `SurveyJobs` in the API (every 5 minutes, tenants with an active survey through `zelvo_survey_tenants()`, advisory lock per tenant) makes the invitations (`survey_invitations`, one per survey, person and occurrence) and queues the new notification **`survey.invited`** (in the app, by email and, for people who turned them on, by WhatsApp or SMS; English and formal Arabic) linking to `/surveys/{invitation}`. The person answers signed in (`GET` and `POST /me/surveys/{id}`, once; 410 when answered or expired); the page carries the GOV-5 notice of whether answers are anonymous and a link to the privacy notice.

**Anonymous answers are never linked to a person**: the answer (`survey_responses`) keeps only the record type, catalog service and group of the ticket and the day it was sent, never the person, the invitation or the ticket (a check constraint keeps person and invitation together); the invitation only records that the person answered, for the frequency limit. **Named answers** keep the person and the ticket; a score at or below the survey's **follow-up value** (0–10, off by default; named after-resolution surveys only) raises a **complaint** (C6) for the person with their own written answers, routed to the ticket's group.

**Results** (`GET /surveys/{id}/results`, `surveys.manage` or `reports.all`, audited): answers, the average score, the **net score** (share of 9–10 minus share of 0–6, in points), the average effort, per question (counts per option or value, averages, the latest 20 text answers without who wrote them), per service, group and month.

## Experience targets, XLAs (task P3, decision 19)

**Experience targets** (`experience_targets`, Settings → Experience targets, `xla.manage`, at most 50) are targets on **happiness** (C6's meter, % of the scale), a survey's **score** (average 0–10) or **effort** (average 1–5, lower is better), the **reopen rate** (% of resolved tickets reopened, lower is better) and the **first-contact rate** (% resolved with at most one public staff reply and never reopened), for all tickets or one record type or catalog service, judged per **month or quarter**. F2's **SLA compliance dashboard shows them beside the SLAs** for the period (met or missed), and the new **experience dashboard** (`ReportKind.Experience`, `/reports/experience`) shows each target over the period and per month or quarter, the number met and missed, and each survey's answers, within the reader's report scope (record types they read, groups they lead; anonymous answers count by their group), with CSV, Excel, PDF and scheduled reports like the other dashboards.

## Permissions

| Permission | Who by default | What |
| --- | --- | --- |
| `improvement.read` | Agents, team leads, executives, tenant administrators | Themes, trends, the register and its exports; a theme's records also need `voice.read` |
| `improvement.manage` | Team leads, tenant administrators | Keep the register, edit themes, "Look now", Settings → Improvement |
| `surveys.manage` | Tenant administrators | Surveys, their results and Settings → Surveys; **never for integrations** (a survey's wording and audience reach people's mailboxes and phones, for the product owner's approval); results also with `reports.all` |
| `xla.manage` | Tenant administrators | Settings → Experience targets |

Integrations may hold `improvement.*` and `xla.manage`. Module 25 must be licensed.

## Data and privacy

Nine tables with row-level security (five of P2, four of P3). Themes hold only the AI's masked title and description; the register holds no personal data beyond owners and who linked records. Erasure (F5) removes a person's tickets' texts as before; theme and register links to their tickets stay, as numbers. Survey invitations of an erased person are deleted, and their named answers lose the person, the ticket and the written answers (the scores stay for the figures); F5's copy of the data includes the person's named survey answers.
