# Event management (tasks N1 and N2, module 22)

Covers module 22 of `docs/requirements.md`: alerts from monitoring tools received by webhook, email or the API; duplicates removed and related alerts grouped; incidents raised when an alert meets the administrator's rules; incidents closed when the alerts clear, if the rule allows it; and (task N2) maintenance windows that suppress alerts for items under planned change.

Decisions of the Phase 3 plan that apply:

- **Decision 10.** Deduplication by the source's key or a fingerprint of chosen fields, then **grouping by a time window** (default 10 minutes) on the same configuration item or items within **two CMDB relationship steps**; no AI grouping (explainable, works without an AI provider).
- **Decision 11.** Alerts by email arrive through an E2 mailbox of the new purpose **Alerts** with parsing rules per sender; such mailboxes never make requester accounts and never reply.
- **Decision 12 (N2).** Maintenance windows from H3 changes (Scheduled and Implementation, their items and what runs on them) plus manual windows; suppressed alerts are kept and shown, never deleted; an alert still firing at the window's end is handled by the event rules then.
- **Decision 22.** Module 22 is licensed separately (`m22-event-management`); development, demo and test licences include it.

## Code

| Piece | Where |
| --- | --- |
| Alerts as records on E7's `monitoring_alerts` (extended), `alert_groups`, `event_rules`, `alert_inbox` (row-level security; migration `EventManagement` with `zelvo_event_job_tenants()`); `mailboxes.purpose`; `monitoring_sources.mailbox_id` | `src/api/Zelvo.Data/Events`, `Connectors/ConnectorEntities.cs`, `ZelvoDbContext.Connectors.cs` |
| Mappings, email parsing rules and the normaliser (webhook JSON, Alertmanager, Zelvo's API format and emails become `IncomingAlert`s) | `src/api/Zelvo.Data/Events/AlertMapping.cs` |
| The event engine: deduplication, flapping, CI lookup, grouping, event rules, incidents, notes, clearing | `src/api/Zelvo.Api/Events/EventEngine.cs`, `EventRules.cs` |
| API: `POST /events/alerts`, `/alert-groups`, `/incidents/{id}/alerts`, `/event-rules`, `/settings/events` | `src/api/Zelvo.Api/Events/EventEndpoints.cs` |
| The event job (email alerts, retention) | `src/api/Zelvo.Api/Events/EventJobs.cs` |
| Webhooks and sources (E7, now handing alerts to the engine) | `src/api/Zelvo.Api/Connectors/ConnectorEndpoints.cs` |
| Alerts mailboxes in the worker | `src/api/Zelvo.Channels/EmailIntake.cs` (`AlertAsync`) |
| Live updates `eventsChanged` | `src/api/Zelvo.Data/Live/LiveUpdateInterceptor.cs`, `src/api/Zelvo.Api/Workspace/LiveUpdates.cs` |
| Notification `alert.group-opened` | `src/api/Zelvo.Notifications/NotificationEvents.cs`, `Texts/en.json`, `Texts/ar.json` |
| Demo seeder `n1-events` | `src/api/Zelvo.Api/Demo/DemoEventsSeeder.cs` |
| Pages `/events`, Settings → Event rules; Settings → Monitoring and Mailboxes; the alerts panel on staff incident pages and in the workspace | `src/web/src/app/[locale]/events`, `src/web/src/app/[locale]/settings/event-rules`, `src/web/src/components/events`, `src/web/src/components/connectors/MonitoringPanel.tsx` |

## Intake

Every intake turns what it receives into `IncomingAlert`s (key, cleared or firing, summary, description, the source's severity word with the impact and urgency its mapping gives, host, IP address, resource id, labels) and hands them to the engine for its monitoring source:

- **Webhooks** (E7, unchanged addresses `/hooks/{tenant}/monitoring/{source}` with the source's token): Prometheus Alertmanager, or any JSON through the source's field mapping (presets for Zabbix and Datadog). Mappings gained the paths of host, IP, resource id and labels, and **fingerprint fields** for tools without an alert id (default: summary and host).
- **Email** (decision 11): a mailbox of purpose **Alerts** (Settings → Mailboxes) is read by the worker like any mailbox, but its emails never reach E2's ticket intake: automatic mail is accepted (monitoring email usually is), loops and DMARC failures are refused, and the monitoring source of format **Email** that names the mailbox reads each email with its **parsing rules per sender** (an address, `@domain` or `*`; a subject expression with named groups `summary`, `key`, `severity`, `host`, `ip`; an optional body expression; an optional clear expression). Each expression is compiled when saved and runs with a 100 ms limit. The parsed alert waits in `alert_inbox`; the API's event job processes it within about 10 seconds. No requester accounts are made and nobody gets a reply; the mailbox log shows the outcome `Alert`.
- **API**: `POST /api/v1/events/alerts` with a source of format **Api** and up to 500 alerts in Zelvo's format (`key`, `status` firing or resolved, `summary`, `description`, `severity` critical, high, medium, low or info, `host`, `ip`, `resourceId`, `labels`), for integrations with the new permission `events.write`.

A source's severity mapping gives impact and urgency 1–3; the alert's **severity** is their sum: 2 Critical, 3 High, 4 Medium, 5 Low, 6 Info.

## The engine

One call per tenant at a time (a transaction-level advisory lock), so grouping always sees the call before:

1. **Deduplication.** One open alert (firing, acknowledged or suppressed) per source and key; the same key again counts up (`count`) and adds a note to the group's incident.
2. **Flapping.** An alert that cleared and fires again within the flapping period (default 15 minutes, 0 off) is the same alert: it reopens with `flapCount` up, its group opens again and a resolved incident is reopened.
3. **Configuration item.** New alerts are matched with G2's identifiers: host name, then IP address, then resource id (`identifiers @> 'hostname=…'`), then an item named like the host. One match links the item; several leave the alert unlinked and say so (`ciMatch` Ambiguous).
4. **Grouping** (decision 10). A new alert joins the most recently active open group with an alert within the grouping window (default 10 minutes) on the same item or on an item within two relationship steps either way; alerts without an item group by the same host. A group whose incident was closed takes no more alerts. The group's **root** is the item whose fault reaches most of the group's other items (G1's impact traversal, three steps), the first alert's on a tie. Its severity is its most serious alert's.
5. **Event rules** decide **once per group**, for its first alert: ordered, the first active rule whose conditions match. Conditions in C3's style: `source`, `severity` (one of, at least, at most), `label.<name>`, `ciClass` (the class or below), `businessService` (reached by the item's impact, ten steps), `title`, `host`, `timeOfDay` (from–to in the tenant's time zone, optional days, past midnight allowed). Actions: **raise an incident** (channel Monitoring, the source's own disabled account as requester, the rule's group or the assignment rules, category, location, a fixed priority or one from the severity; the alert's item linked to the incident), **add to the group's incident** (when it has one), **notify** (B5 recipients of the rule, only people with `events.read`, event `alert.group-opened`) or **ignore**. Raising and adding can also notify. Later alerts of the group are added to its incident with a note and their item linked. No matching rule: the group is kept in the console (`Unmatched`).
6. **Clearing.** A cleared alert adds a note; when no alert of the group is open the group clears and, when its rule said **close the incident when the group clears** (off by default), the incident is resolved.

E7's per-source settings (group, category, location, resolve on clear) **moved into an event rule per source**: the migration made one for every existing source (`Alerts of <name>`, the source as its only condition), and every existing alert became a group of its own with its incident. Adding a source in Settings → Monitoring adds such a rule too, unless `createRule` is false, so sources keep raising incidents as before until the administrator changes the rules.

## The event console

`/events` (`events.read`: agents, team leads, executives, administrators) lists open groups (or cleared, or all), most recently active first: severity (a word, not only colour), state, what the rule decided, the root item, the rule, the incident, open and total alerts, sources and the last alert. "Show alerts" loads the group's alerts (summary, severity, state, item or host with whether it was found, source, count and flapping, last time). Open groups are **acknowledged with a note** (If-Match; audited); their open alerts show as acknowledged and later alerts of the group join acknowledged. The list follows live updates (`eventsChanged` on B4's channel to holders of `events.read`; it reloads through the API). Staff incident pages and the workspace show the incident's alert groups and alerts.

## Retention

Cleared alerts are kept 90 days, then removed by the hourly part of the event job, **except alerts of groups that have an incident**, which stay with the incident's history; emptied groups without an incident go too, and processed inbox rows after 90 days.

## Permissions, licence, audit

- `events.read` (agents, team leads, executives, administrators), `events.write` (none by default; for integrations), `events.manage` (tenant administrators; **never for integrations**, for the product owner's approval).
- Module 22 (`m22-event-management`) gates the events API, the console and the rules (`ForModule`), and the email inbox processing. E7's webhooks belong to module 14 and keep working through the engine with the migrated rules.
- Audited: `events.alerts.received` (per call, with counts), `events.group-opened`, `events.group-cleared`, `events.group-acknowledged`, `events.rules-ordered` and every rule change (field-level, `IAuditedEntity`).

## Not built in N1

No AI grouping (decision 10). Alert load testing (decision 13) is L2's. The monitoring source of an email alert names one mailbox; several sources per mailbox are not supported.
