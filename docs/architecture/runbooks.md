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

A **dry run** (`POST /runbooks/{id}/dry-run`) goes through the same engine but sends nothing: scripts run as module 28 dry runs (every change refused), other steps show the request they would send and take the sample answer, and the rollback steps' requests are shown too. A holder of `runbooks.approve` **other than the draft's author and last editor** approves a version (409 `four-eyes`; the tenant setting `runbooks.settings.selfApproval`, off by default), only after a dry run of exactly that content succeeded (409 `dry-run-required`; the content's SHA-256 is compared, 409 `draft-changed`), and sets the risk level.

### Runs

`POST /runbooks/{id}/run` for holders of `runbooks.run` (agents and team leads), only for tickets, alerts and items they may see. Running a Low or Medium runbook by hand is the person's approval; High always needs one per run (409 `approval-needed`; task R2). The run (`runbook_runs`, numbered `RBK-000123/4`) is carried out by `RunbookJobs` in the API: woken at once, else every two seconds, one lease per run, at most 8 at a time per instance.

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

### Screens

Operations → **Runbooks** (list, and the record page with Details, Steps, Versions, Runs and History), **Runs**, a *Runbook* tab on incident pages and in the workspace, a *Runbooks* section on alert groups and a tab on configuration items, and Settings → Operations → **Automation**. Steps are moved with buttons that keep the focus and announce the new position (WCAG 2.2 2.5.7).

### Data

`runbooks`, `runbook_versions`, `runbook_runs`, `runbook_run_steps`, `runbook_number_sequences`, all with row-level security (migration `Runbooks`); `zelvo_runbook_due_tenants()` for the job.

### Demo

Seeder `r1-runbooks`: *Clear temporary files* / «مسح الملفات المؤقتة» (Low; a script against the directory mock, then a check) with a finished run on the sample alert's incident, and *Restart the web service* / «إعادة تشغيل خدمة الويب» (High, a standard change; a job on `deploy/compose/automation-mock`, a stand-in for AAP/AWX at `automation.demo.zelvo.test:8100`, then a health check). Each has its dry run. A host name with "unreachable" makes the mock's job fail, to show a rollback.
