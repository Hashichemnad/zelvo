# Self-healing runbooks (module 29)

Module 29 (`m29-runbooks`, `LicensedModules.Phase4`) keeps the approved steps that fix a known fault and carries them out: started by hand from an incident, an alert, a configuration item or the runbook itself (task R1), by rules and by the AI under guard rails (task R2), and delivered in connector packages for the customer's automation platforms (task R3). Without the module in the license the permissions never apply, the endpoints answer 403 `module-not-licensed` and the jobs do nothing.

Phase 4 plan decisions 9–13 are built as recommended and still open for the product owner's confirmation. **Zelvo reaches only APIs it already governs** (decision 9): approved scripts (module 28), REST connector operations, tools of the customer's MCP servers and jobs on the customer's automation platform. It opens no SSH or WinRM sessions and installs no agent on servers.

## Runbooks and versions (task R1)

`runbooks` hold the number (`RBK-000123`), the key, the bilingual name and description, and whether the runbook is on. What it does is in `runbook_versions`: Draft → Approved → Superseded (or Discarded), one draft and one approved version at a time. **Any change is a new version** (decision 10).

A version holds:

- **what it may act on**: configuration item classes (with those below), named items, and the groups whose tickets it may act for; empty means any;
- **inputs**: the same small schema as scripts (Text, Number, Boolean, Json), required or not, with a default filled in from `{{alert.*}}`, `{{alert.label.<name>}}`, `{{incident.*}}`, `{{item.*}}` (attributes included) and `{{person.*}}`. Values are data: placeholders inside a value are never filled in turn;
- **steps** in order (at most 50);
- whether it **changes systems**, with the standard change template its runs are recorded as; the proposed and the approved **risk level**.

| Step type | What it does |
| --- | --- |
| Script | Runs the script version that was approved when the draft was saved (module 28), as the script's own identity |
| Connector | One operation of an E7 REST connector; its texts take the step's inputs as `{{input.<key>}}` |
| Mcp | One tool of a customer's MCP server that an administrator turned on |
| Automation | Starts a job through one operation, looks at its state through another every 5–600 seconds until it says one of the named states, then reads its output |
| Check | Compares an earlier step's output or `alert.state` with a value, with tries and a wait; another try reads the value again when that step only reads |
| Wait | 1 second to 7 days |
| Confirm | Asks a person a question before going on |

Every step has a time limit, an optional condition that makes it fail although the call worked, "go on when this fails", an optional **rollback step**, and a sample answer for dry runs. Steps **pin** what they use: the script version, and a hash of the connector's address, sign-in and operation or of the tool's schema. When one of them changes, the runbook refuses to run (409 `runbook-changed`) until a new version is approved. Problems of a draft are listed with their step and stop its approval; unfinished drafts can be saved.

### Dry run and approval

A **dry run** (`POST /runbooks/{id}/dry-run`) is given the runbook's values (the page asks for them, plain defaults filled in) and goes through the same engine but sends nothing: scripts run as module 28 dry runs (every change refused), other steps show the request they would send and take the sample answer, and the rollback steps' requests are shown too. A holder of `runbooks.approve` **other than the draft's author and last editor** approves a version (409 `four-eyes`; the tenant setting `runbooks.settings.selfApproval`, off by default), only after a dry run of exactly that content succeeded (409 `dry-run-required`; the content's SHA-256 is compared, 409 `draft-changed`), and sets the risk level.

### Runs

`POST /runbooks/{id}/run` for holders of `runbooks.run` (agents and team leads), only for tickets, alerts and items they may see. Running a Low or Medium runbook by hand is the person's approval; High always needs one per run (409 `approval-needed`; `askApproval: true` asks for it, see Automatic runs). The run (`runbook_runs`, numbered `RBK-000123/4`) is carried out by `RunbookJobs` in the API: woken at once, else every two seconds, one lease per run, at most 8 at a time per instance.

- **Every step is saved before it is sent.** If the API stops while a step runs, the step fails as `interrupted` and is **never sent twice**.
- When a step fails, the rollback steps of the steps before it run in reverse order: the run ends as *Failed and undone*, or *Failed* when there was nothing to undo or a rollback failed (`rollback-failed`).
- Requests, outputs and errors are kept **masked** and are for staff only. Unmasked values live only in the run's working copy, which is emptied when it ends.
- `runbookChanged` on the live channel (the run's id to holders of `runbooks.run`) makes the page read the run again; otherwise it polls.
- When it ends, an **internal note** in the ticket's language names each step's outcome, written by the runbook's own disabled account.
- A person may stop a run (`POST /runbook-runs/{id}/stop`): the step under way finishes, nothing is undone. *Ask a person* steps are answered with `…/confirm`.
- A run that **changes systems** raises, submits and starts a **standard change** (module 17) from the runbook's template, linked to the item. In a **blackout** it is refused (409 `blackout`) unless an approved emergency change that covers the item is named. A successful run closes the change as successful; any other leaves it for the change manager's review.

### Access and audit

| Permission | Holders by default |
| --- | --- |
| `runbooks.run` | Agents, team leads |
| `runbooks.manage`, `runbooks.approve` | Tenant administrators |

None of them can be given to integrations. Audited: `runbooks.draft.saved`, `runbooks.draft.discarded`, `runbooks.version.approved` (risk and content hash), `runbooks.dry-run.started`/`.finished`, `runbooks.run.started`/`.finished`/`.confirmed`/`.refused`/`.stopped`, `runbooks.settings.changed`, and field changes of the runbook.

### Clients

In an organisation that serves clients (module 30, `multi-client.md`), runbooks, their versions and settings are the organisation's and shared by all its clients, so writing, approving and pausing them needs every client (`ClientAccessRules.NeedAllClients`). Runs, their steps and suggestions belong to the client of what they are for, in the database (migration `RunbookClients`, `EnableClientThrough` on the incident, alert group and configuration item); a run without a target is the organisation's own.

- A run whose incident, alert group and item belong to different clients, or that would call another client's connector, is refused (409 `target-not-allowed`), also for administrators; an automatic start passes over such a runbook.
- Scripts of a run see only the client's records, or the organisation's own when it is for no client.
- Its standard change is the client's, for a group that serves it, and is assigned to the person who started it, or to nobody. An emergency change named for a run must be the client's or the organisation's.
- Only people who serve the client are asked for approval, told about failures and hear of the run live. Blackouts and maintenance windows of other clients do not hold it back; the limits an hour count every client's runs.
- The client's copy of its data leaves runs out (the organisation's own technical work); erasing the client removes them.

### Screens

Operations → **Runbooks** (list, and the record page with Details, Steps, Versions, Runs and History), **Runs**, a *Runbook* tab on incident pages and in the workspace, a *Runbooks* section on alert groups and a tab on configuration items, and Settings → Operations → **Automation**. Steps are moved with buttons that keep the focus and announce the new position (WCAG 2.2 2.5.7).

### Data

`runbooks`, `runbook_versions`, `runbook_runs`, `runbook_run_steps`, `runbook_number_sequences`, all with row-level security (migration `Runbooks`); `zelvo_runbook_due_tenants()` for the job.

### Demo

Seeder `r1-runbooks`: *Clear temporary files* / «مسح الملفات المؤقتة» (Low; a script against the directory mock, then a check) with a finished run on the sample alert's incident, and *Restart the web service* / «إعادة تشغيل خدمة الويب» (High, a standard change; a job on `deploy/compose/automation-mock`, a stand-in for AAP/AWX at `automation.demo.zelvo.test:8100`, then a health check). Each has its dry run. A host name with "unreachable" makes the mock's job fail, to show a rollback.

## Automatic runs (task R2)

Decisions 11 and 13 of the Phase 4 plan, built as recommended.

### What starts a runbook

| Start | Set up where |
| --- | --- |
| **A trigger of the runbook** | The version's *Automatic runs* section (`automatic`, part of the approved content and its hash): up to 10 triggers for new alert groups (N1's conditions: source, severity, class, business service, `label.<name>`, text, host, time of day) or new incidents (category and below, class of a linked item and below, priority). *Start by itself* off: the runbook is only offered |
| **An event rule** | Action **Run a runbook** (`RunRunbook`). The group's outcome is *Runbook at work*; the rule's group, category and priority are those of the incident people get if it does not help |
| **A workflow rule** | Action **Run a runbook** (`type: "runbook"`), for incidents |
| **The AI** | Feature `runbookSuggest` (off until set up), below |

The change that causes a start writes a row to `runbook_signals` in the same transaction (`RunbookSignalInterceptor`, `EventEngine`); `RunbookJobs` handles it within two seconds. The rule's runbook goes first, then the first matching runbook that may start itself, then the AI. One automatic start per incident or alert group.

### Risk

- **Low** starts at once.
- **Medium** and **High** first make a dry run of exactly this run (the *preview*) and then wait in **Approvals for automation** (`/ai-approvals`, the queue of module 9 renamed; `mcp_actions` rows with `runbook_run_id`) for a holder of `runbooks.run` in the ticket's group. **High** that changes systems also needs a holder of `changes.manage`: two approvals by two different people, neither of them the one who asked. The approver sees the values, the alerts, the preview and what depends on the item (H5's blast radius). An approval not given within 24 hours expires. If something forbids the start when the last approval is given (a blackout, a pause), the answer says so and the approval keeps waiting.
- A run started by hand counts as approval for Low and Medium, never for High.

### Guard rails

Checked in order before every automatic start, in one transaction under a lock per tenant (`RunbookStarter`):

| Guard | Default | Code |
| --- | --- | --- |
| The tenant's kill switch (Settings → Operations → Automation, also on the admin home) | off | `automation-paused` |
| The runbook's circuit breaker: paused by a person, or by Zelvo after N failures in a row | 3 | `circuit-open` |
| Already running on this item | — | `already-running` |
| Runs per item in an hour (1–60) | 3 | `limit-item` |
| Automatic runs of the tenant in an hour (1–1,000) | 100 | `limit-tenant` |
| Maintenance window (N2), unless the version allows it | not allowed | `maintenance` |
| Blackout period (H3), for runs that change systems | — | `blackout` |
| Runs at the same time (1–20); waits and tries again for some minutes | 2 | `limit-concurrent` |

A start that is held back is audited (`runbooks.automatic.refused`) and goes to people.

### Afterwards

An automatic run for an alert group **waits for the alerts to clear** (`Verifying`, `verifyMinutes`, 0–240, 10 by default); alerts that stay make it fail as `not-verified`. A run a person started ends with its steps, because they see the alerts and judge the result themselves. Whenever an automatic run fails, is refused, expires or is held back, **people get an incident with what it did**: a note on the ticket there is, or the incident of the event rule raised now. Consecutive failures open the circuit breaker; a person resumes the runbook (`POST /runbooks/{id}/automatic/resume`).

### The AI's part

The AI **only chooses** (decision 13). It gets the incident or alerts (masked, through the E4 gateway) and the approved runbooks whose triggers match, by reference (`r1`, `r2`…), and answers with a reference, values for the inputs, a confidence and a reason. `RunbookChooser` accepts only a reference that was offered and values that fit the runbook's inputs, which are then used as data. It never writes steps, code or commands. The answer is a **suggestion** (`runbook_suggestions`) on the incident or alert group with **Run** (Low), **Ask for approval** (Medium, High) or **Dismiss**; only with the tenant setting *The AI may start low-risk runbooks* (off by default) does a low-risk one start itself, under the same guard rails.

### Endpoints

`GET /runbook-automation` (paused, circuit breakers, runs in the last hour), `PUT /settings/runbooks/pause`, `POST /runbooks/{id}/automatic/pause` and `…/resume` (`runbooks.manage`); `GET /runbook-suggestions`, `POST /runbook-suggestions/{id}/run` and `…/dismiss` (`runbooks.run`); `GET /ai/approvals?kind=runbook`, `GET /ai/approvals/{id}/runbook`, `…/approve`, `…/reject`.

Audited besides R1's: `runbooks.run.requested`, `.approved`, `.rejected`, `runbooks.automatic.paused`, `.resumed`, `.refused`, `runbooks.suggested`, `runbooks.suggestion.dismissed`. Automatic starts are audited as the system, AI choices with the AI call's id. Notifications: `runbook.approval-requested` (those who may approve), `runbook.failed` (the ticket's group or team leads), `runbook.paused` (holders of `runbooks.manage`).

### Data and demo

`runbook_signals`, `runbook_suggestions` (row-level security), new columns of `runbooks`, `runbook_versions`, `runbook_runs`, `mcp_actions`, `event_rules` and `alert_groups` (migration `RunbookAutomaticRuns`).

Seeder `r2-automatic-runbooks`: the event rule *Clear full disks first* and a Prometheus disk alert that *Clear temporary files* cleared without an incident, and the sample agent's request to restart the web service, waiting for a colleague and a change manager with its preview.

Load target (decision 23): 10 automatic runs a minute per tenant with the p95 start under 5 seconds; the measurement belongs to task L3.

## Runbooks in packages (task R3)

Connector packages of the integration library (module 27, [integration-library.md](integration-library.md)) may bring runbooks. **A package never approves them**: they are installed as drafts and need a dry run and the approval of a holder of `runbooks.approve` other than the administrator who installed the package, like any other version.

### In the package

`content.json` lists `runbooks`: key, bilingual name and description, inputs, steps, `changesSystems`, `proposedRisk` and, optionally, `automatic`. Steps have the shape of module 29 with the package's own keys instead of ids (`"automation": { "connector": "ansible", "start": … }`, `"script": { "script": … }`); input defaults may use `{{settings.key}}`. The manifest **declares** each one: its steps (`automation:ansible/launch-host-job`, `rollback:…`, `check`), the hosts they reach, the Zelvo permissions its scripts act with, the risk it proposes and whether it changes systems.

At import and again at approval (`LibraryRunbooks.Check`) a runbook goes through the checks of a draft, against the package's own connectors and scripts, and must do **exactly what its declaration says** (`runbook-not-declared`). Refused as well: connectors or scripts that are not in the package, tools of MCP servers, triggers that start a runbook by themselves (only an administrator turns that on) and triggers on one organisation's own records.

### Installing, configuring, upgrading

1. **Approving the package** makes each runbook (`RBK-…`, source `ConnectorPackage`), switched off, with a draft. A runbook with the same key is kept or replaced as chosen; replacing makes a new draft, and the approved version keeps running until the new one is approved. What the organisation set on the earlier version stays: the items and groups it may act on, its change template and its triggers.
2. **Configuring the package** fills the settings into the drafts, pins the steps to the connectors as set up and switches the runbooks on. A draft that says what the approved version already does is dropped, so an upgrade that changes nothing asks for no new approval.
3. A runbook that changes systems needs the organisation's **standard change template**, chosen on the draft; until then the draft names the problem `change-template-required`.
4. **Removing the package** switches its runbooks off and keeps them with their runs.

Changing the platform's address or an operation changes the connector's hash: the approved version then refuses to run (409 `runbook-changed`) until a new version is approved. Without module 29 in the license the runbooks stay as drafts nobody can run.

### Automation platforms

| Package | Starts | Follows | Output |
| --- | --- | --- | --- |
| `ansible-automation` | `POST …/v2/job_templates/<n>/launch/` with `extra_vars` `target_host` and `service_name` | `GET …/v2/jobs/<id>/` until `successful`, or `failed`, `error`, `canceled` | The end of the job's output |
| `azure-automation` | `PUT …/automationAccounts/<account>/jobs/<run id>` with `ComputerName` and `ServiceName`, on the hybrid worker group when one is set | `Completed`, or `Failed`, `Stopped`, `Suspended` | The first record of the output stream |
| `rundeck` | `POST /api/41/job/<id>/run` with the options `host` and `service` | `succeeded`, or `failed`, `aborted`, `timedout` and others | The last line of the log |

Each brings two sample runbooks, *Restart a service* (Medium) and *Clear a server's disk* (Low; it proposes a trigger on alerts of high severity whose title contains "disk"). The host comes from the configuration item; the job is set in the package's settings or on the runbook. The job template, runbook or job is the customer's: it decides what is done with the host and the service, and should check them. Variables are always sent as named JSON values, never as text the platform would parse.

`intune-actions` 1.1.0 adds *Sync a managed device* (Low) and *Restart a managed device* (Medium, a standard change). Both find the device by its exact name and stop when none or more than one has it; the restart asks a person first whether the user saved their work.

`{{run.id}}` is a new placeholder in steps, unique per run, for platforms where the caller names the job (Azure). A runbook with two jobs must make their names differ, for example `{{run.id}}-2`.

### Demo

The demo's *Restart the web service* runbook uses `deploy/compose/automation-mock`, which answers as AWX does. Packages must be signed, so the demo installs none itself; `scripts/e2e-connector-package.sh` signs `ansible-automation` with a throwaway key for the end-to-end journey. Not tried against a real Ansible Automation Platform, AWX, Azure Automation account, Rundeck server or Intune tenant.
