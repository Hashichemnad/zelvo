# Post-incident reviews (module 24)

Task **P1** builds AI post-incident reviews for major incidents (requirements module 24; product owner decision 16 of the Phase 3 plan, built as recommended and still open in the plan for confirmation). Zelvo builds a review's **timeline** and **impact** from the incident's own records; the AI feature `incidentReview`, when set up, drafts the texts; the **incident manager** edits and approves the review; its **action items** become tracked tasks, problems, changes or improvement items. Module 24 is licensed separately (`m24-post-incident-reviews`, decision 22): without it `reviews.read` does not apply, the endpoints answer 403 `module-not-licensed` and the job does nothing.

## Code

| Part | Where |
| --- | --- |
| Entities and configuration | `Zelvo.Data/Reviews/ReviewEntities.cs`, `ZelvoDbContext.Reviews.cs`; `request_tasks.review_id`; migration `PostIncidentReviews` |
| Timeline and impact | `Zelvo.Api/Reviews/ReviewBuilder.cs` |
| Starting, refreshing and drafting | `Zelvo.Api/Reviews/ReviewService.cs`; the AI call in `Zelvo.Ai/Features/IncidentReviewDrafter.cs` |
| Endpoints and settings | `Zelvo.Api/Reviews/ReviewEndpoints.cs`, `ReviewSetup.cs` (with `ReviewJobs` for required reviews) |
| Action items as tasks | `Zelvo.Api/Catalog/RequestTaskEndpoints.cs` (review tasks), `Zelvo.Notifications/WorkflowNotificationSources.cs` (`review.action-assigned`) |
| PDF | `Zelvo.Api/Reviews/ReviewSheets.cs` (texts in the export's language), `Zelvo.Tickets/Reports/ReviewDocument.cs` (export kind `IncidentReview`, made by the worker) |
| Web | `/reviews`, `/reviews/[id]`, `/settings/reviews`, the review panel on staff incident pages, My tasks; `src/web/src/components/reviews`, `src/web/src/lib/reviews.ts` |
| Demo | `Zelvo.Api/Demo/DemoReviewsSeeder.cs` (`p1-reviews`) |

## Which incidents are reviewed (decision 16)

- **Major incidents and P1 incidents, once resolved or closed** (`ReviewService.NotReviewable`): 422 `not-reviewable` otherwise; one review per incident (409 `review-exists`).
- Settings → Post-incident reviews (`reviews.settings`, `settings.manage`): **Offered** (default: the staff incident page offers "Start the review" to incident managers; P1 incidents on request) or **Required** (the API job `ReviewJobs`, every 5 minutes for tenants found by `zelvo_review_job_tenants()`, under an advisory lock per tenant, starts a review for each major incident resolved in the last 30 days without one, at most 20 a run, and drafts it with the AI when the feature is on). A required review is started as the system and audited `reviews.created` with `by: zelvo`, and the incident managers (holders of `incidents.major`) get **`review.started`** (task M4; in the app and by email, English and formal Arabic, linking the review).
- Numbers `PIR-000123` (prefix in the settings, `review_number_sequences`, never reused).

## The timeline and impact

`ReviewBuilder` reads, oldest first, at most 300 entries, each with a reference (`e1`, `e2`, …) and its **source** (decision 16: every statement points to its source event):

| Source | Entries |
| --- | --- |
| The incident's audit history | raised, state changes, assignment, group, priority, declared major |
| Major-incident updates (B1) | each update with its audience |
| The conversation (B4, E2) | public replies and internal notes as 280-character excerpts |
| Chats (E2) | chats that became or joined the incident |
| Alerts and alert groups (N1) | alerts fired and cleared, alert groups opened |
| Linked changes (H3) | changes linked to the incident: started, implemented |
| Child incidents | raised and resolved |

Timeline entries never name people (blameless reviews). The incident manager hides entries (left out of the AI draft and the PDF) and adds notes; building the timeline again keeps them.

The **impact figures**: when it started, was declared major and was resolved, the duration, priority, child incidents, distinct requesters of the incident and its children, configuration items, the **business services affected and the people affected** (G1's impact traversal of the incident's and children's items, counted as H5's blast radius counts them), monitoring alerts, and the response and resolution SLA results (B3).

## The AI draft

`POST /incident-reviews/{id}/draft` (draft only, `incidents.major`) with `language` `en` or `ar` (the incident's by default: its requester's language, else the tenant's) calls the gateway with the feature **`incidentReview`** (Settings → AI → Features, off until set up; 409 `ai-unavailable` otherwise): the incident's number, title, description and resolution notes, the visible timeline entries by reference, the impact figures, and the linked problems' root cause, 5 Whys and fishbone (H1) when there are any. The requesters' and commenters' names and email addresses are masked. The instructions ask for a blameless review in that language (formal Modern Standard Arabic for Arabic) built only on the data, and JSON with a title, summary, impact, root cause, lessons and up to 10 action items (Task, Problem, Change or Improvement), each with its sources.

What comes back is checked: **sources that are not references of the timeline are dropped** (so a statement can only point to a real event), unknown kinds become Task, texts are cut to their limits. The draft replaces that language's texts and merges the sources per section (`incident_reviews.sources`); the first draft adds the action items (`proposed_by_ai`), a later draft in the other language fills in their other language in order. Each draft is audited (`reviews.drafted` with the AI call) and the call is in the AI log (E4).

## Editing and approval

- Incident managers (holders of `incidents.major`, decision 16) edit **drafts** only (409 `review-status` otherwise): title, summary, impact, root cause and lessons in English and Arabic (up to 10,000 characters each), timeline marks; If-Match with the row version (412 `version-mismatch`). Every change is audited (`reviews.edited` with the fields).
- **Send for approval** needs a summary; the other incident managers get **`review.requested`**.
- **Approve**: another incident manager than the review's author and the person who sent it (409 `four-eyes`), unless Settings allows self-approval (off by default). The writers get **`review.approved`**. Approved reviews no longer change.
- **Send back** with a reason returns it to draft.
- Reviews are **staff only** (`reviews.read`: agents, team leads, executives, administrators); requesters never see them.

## Action items

Each action item (`review_actions`, at most 30 a review) is proposed by the AI or added by an incident manager, then **raised** (`POST …/actions/{id}/raise`, the review row locked so it is raised once; 409 `action-decided`) as what it is:

- **Task**: H3's generalised `request_tasks`, attached to the review (`review_id`) and stored on the reviewed incident's ticket, open at once for its **owner group** (required) and person, due at the end of its due date in the tenant's time zone; listed in **My tasks** with the review's number and "Overdue" when past due; worked on by the assignee and the group's members with `reviews.read`, given to people by holders of `incidents.major` or the group's team leads; locked by their review, so they can be done after the incident closed; finishing one never moves the incident. Opening it sends **`review.action-assigned`** (to the person, else the group's members) instead of `task.assigned`.
- **Problem** (`problems.edit`): raised through H1's `ProblemCore.CreateAsync` with the incident linked.
- **Change** (`changes.edit`): a normal change through H3's `ChangeCore.CreateAsync`, linked as fixing the problems the incident is linked to.
- **Improvement** (`improvement.manage`): an item of the P2 register with source `Review`, the incident linked.

or **dismissed**. The review shows each action's task state (and overdue), problem, change or improvement item; it links its incident, the incident's problems and the changes linked to the incident or its problems. Raising and dismissing are audited (`reviews.action.raised`, `.dismissed`).

## PDF

`POST /incident-reviews/{id}/exports` with `en` or `ar` (`reviews.read`, a person; audited `reviews.exported`): the API writes every text in that language with the asker's calendar and digits (`ReviewSheets`), the worker renders it with F1's headless Chromium (`ReviewDocument`): facts, sections with the references they rest on, action items and the timeline with each entry's source, right to left in Arabic, "Powered by Zelvo" in the footer, the installation's hidden mark (F6).

## Data

Three tables with row-level security: `incident_reviews` (one per incident), `review_actions`, `review_number_sequences`; `request_tasks.review_id`; export kind `IncidentReview`. Missing translations of approved reviews are reported (`ReviewMissingTranslations`).

## Demo

`p1-reviews`: in each sample organisation last month's outage (the online payment service for the government entity, the VPN for the company) as a closed major incident with two child incidents and its updates, and its review written as the incident manager and the AI would (the demo has AI off, so the texts are sample data without an AI call), sent by the team lead and approved by the administrator, with an open task for the agent, a task done and an improvement action still proposed.

## Not built

Editing the AI's prompt, and attachments on reviews. (Task M4 added the notification when Zelvo starts a required review: `review.started`, see Notifications.)
