# Server-side scripts (module 28, task X1)

Sandboxed server-side scripts for logic the no-code builders (C1 forms, C3 workflow rules, E7 connectors) cannot express. Product owner decisions 1–3 of the Phase 3 plan, approved 2026-11-29:

1. **Engine:** JavaScript run by **Jint** (BSD-2-Clause, pure .NET), in its own locked-down **`script-runner`** container. WebAssembly (Wasmtime with QuickJS) stays the fallback behind the same runner interface if the penetration test asks for stronger isolation.
2. **Where scripts run and what they reach:** the workflow action **Run a script**, **schedules**, **actions** of the virtual agent (V2) and **app packages** (K3). Scripts never run inside a save, behind a public endpoint or in the browser. They reach Zelvo only through its REST API as their own identity, and other systems only on hosts approved for each script.
3. **Approval:** a version runs only once a holder of **`scripts.approve`** other than its author and last editor approves it (four-eyes). The tenant setting "Authors may approve their own versions" (off by default) is for organisations with a single administrator.

## Parts

| Part | Where | What it does |
| --- | --- | --- |
| Engine | `src/api/Zelvo.Scripts.Engine` | `ScriptEngine.Run`: one fresh Jint engine per run with the limits, the frozen `zelvo` host object, syntax check (`CheckSyntax`), and `ApiScriptHost`, which calls the API with the run's token. No database or secrets. |
| Runner | `src/script-runner/Zelvo.ScriptRunner` | ASP.NET Core service: `POST /run` (shared token `ZELVO_SCRIPT_RUNNER_TOKEN`, constant-time check), `GET /health`. At most `ScriptRunner:MaxConcurrentRuns` runs at a time (default 4); more get `runner-busy`. Logs only the run id, outcome and duration, never code, input, output or the script's log. |
| Shared | `src/api/Zelvo.Scripts` | Run tokens, the runner client (`HttpScriptRunner`), `ScriptExecutor` (tenant limit, token, call, masked record, audit), schedules, the workflow action's inputs and outputs (`ScriptRunProcessor`) and the worker's `ScriptJob`. |
| API | `src/api/Zelvo.Api/Scripts` | Settings → Scripts endpoints, the runtime endpoints the runner calls, the dry-run guard, app package installation of scripts. |
| Web | `src/web/src/components/scripts`, `/settings/scripts` | The list, the editor, test runs, secrets, schedule and runs. |

## Data (migration `Scripts`, row-level security on all four tables)

- `scripts`: key (never changes), bilingual name and description, on or off, the script's integration identity (`api_clients` row of the new kind **`Script`**, no credential of its own, not listed in Settings → Integrations), the approved version that runs, schedule (none, every 5–1,440 minutes, daily, weekly or monthly at a time in the tenant's time zone, with its input), the app that brought it, the disabled account that writes its notes.
- `script_versions`: number, code (at most 200 KB), inputs and outputs (`{ key, label, type, required }`, types Text, Number, Boolean, JSON), approved hosts (exact host names, optional port, at most 20), role and scopes, time limit (1–30 s, default 5), state Draft → Approved → Superseded (or Discarded), source Manual or AppPackage, author, last editor, approver. One draft and one approved version per script (partial unique indexes). The whole version is approved, access included; the identity's role and scopes follow the approved version.
- `script_secrets`: named secrets (`^[A-Za-z][A-Za-z0-9_]{0,63}$`, at most 20 per script, 8 KB) encrypted with `Zelvo.Secrets` (purpose `script:<id>.secret.<id>`), never returned.
- `script_runs`: trigger (Test, Manual, Workflow, Schedule, Action), dry run, status (Queued, Running, Succeeded, Failed), code and error, input, output and log **masked** (`PersonalDataMasker`), duration, allocated memory, host calls, ticket and rule, attempts, the run token's prefix and SHA-256 (cleared when the run ends). Kept 30 days (`zelvo_purge_script_runs`, which also ends runs a stopped process left running as `interrupted`). `zelvo_script_due_tenants()` lists tenants with work for the worker.

## The sandbox

Each run gets a new Jint engine in strict mode with:

| Limit | Default | Maximum |
| --- | --- | --- |
| Time (wall clock, host calls included) | 5 s (the version's) | 30 s |
| Memory allocated | 32 MB | 32 MB |
| Statements | 10,000,000 | — |
| Recursion depth | 256 | — |
| Output (JSON) | 256 KB | — |
| Host calls (`zelvo.api`, `zelvo.http`, `zelvo.secrets`) | 100 | — |
| Log | 200 entries of 2,000 characters | — |

No CLR interop is enabled and every host function takes and returns **JSON text only**, so no .NET object reaches a script; `eval` and `new Function` are off (string compilation disabled); there are no timers, modules, `require`, file system or network. The `zelvo` object and `console` are frozen and built by a bootstrap function that closes over the one native function, which scripts never see. A script defines `function run(input)` (async allowed) and returns an object; its keys are the outputs. Refused host calls throw an `Error` with a `code` (for example `host-not-approved`, `script-dry-run`).

The container: its own image, no Docker socket, read-only file system, all capabilities dropped, no new privileges, CPU 1, memory 512 MB and 128 processes (Compose; Helm the same with restricted pod security), and **its only network is the internal `scripts` network** (Compose `internal: true`; Helm network policies: ingress from the API and the worker, egress only to the API and DNS). It holds no database connection, key or secret other than the shared token. In release builds it checks its own files against the signed release manifest like every Zelvo service (F6).

TypeScript definitions of the host object for authors: `GET /api/v1/scripts/types` (`Zelvo.Scripts.Engine/Types/zelvo-scripts.d.ts`), linked from the editor.

## Identity and the API

A run gets a **token** (`zvs_<12-character prefix>_<256 random bits>`, only its SHA-256 kept on the run) valid while the run is Running and until its time limit plus 15 seconds. The runner sends it in `X-Api-Key` with the run's tenant in `X-Zelvo-Tenant`. The API key handler recognises it and signs the request in as the script's integration with **the role and scopes of the version that runs** (a draft's during a test run), never the permissions in `PermissionCatalog.NotForIntegrations` (which now include `scripts.manage` and `scripts.approve`). Everything else is as for integrations: rate limits, the integration log, audit entries with the script's identity as the actor.

**Test runs** are dry runs: `ScriptDryRunMiddleware` answers every non-GET request made with a dry run's token with 403 `script-dry-run`, and `zelvo.http` allows only GET and HEAD.

The runtime endpoints the runner calls (`/api/v1/script-runtime/http`, `/api/v1/script-runtime/secrets/{name}`) accept only a running run's token, are left out of the OpenAPI document and are **never routed by the proxy** (Caddy answers 404 there, like `/api/v1/hooks`; checked in CI's hardened install). `zelvo.http` requests are made **by the API**: method, headers (no Host, Content-Length, connection or proxy headers), body at most 1 MB, the URL's host (and port) must be one of the version's approved hosts, then the outgoing-request policy of `Scripts:Network` applies (HTTPS only unless `AllowInsecureHttp`, internal networks only when listed in `AllowedPrivateNetworks`, checked after DNS), without redirects, cookies or proxies, within the run's remaining time, answer at most 1 MB; each call is in the integration log (`script.http`, bodies masked). Reading a secret is audited (`scripts.secret.read`).

## Where scripts run

- **Test run** (`POST /scripts/{id}/test`, `scripts.manage`): the draft, else the approved version, against sample input; synchronous; dry run.
- **Run now** (`POST /scripts/{id}/run`): the approved version, changes allowed; the script must be on.
- **Workflow action "Run a script"** (C3, `type: "script"`): queued with the change (`WorkflowRuleInterceptor` adds a Queued run), run by the worker after commit. Inputs are text with the connectors' placeholders (`{{ticket.number}}`, `{{requester.email}}`, … filled by `RestRunner.ValuesAsync`), typed per input, plus `input.ticket` (`id`, `number`, `type`). The outputs become an **internal note** (labels of the declared outputs, by the script's disabled account) and, for outputs mapped in `fields`, **answers on the ticket's form**, each checked by the form engine with the field's own checks; fields with personal data, files, people, places, signatures and tables are never filled, and a ticket whose form lacks the field is left as it is. A busy or unreachable runner is retried after 30 s, 1, 5, 15 and 60 minutes; the tenant's runs-a-minute limit delays queued runs by a minute.
- **Schedules**: the worker queues a run with the schedule's input when it is due and works out the next time.
- **Actions** (V2): `ScriptExecutor.ExecuteAsync` with trigger `Action`.
- **App packages** (K3): `zelvo-app/1` packages carry the app's scripts and those its rules run, as their approved versions (`scripts`, each with the id its rules name, the role by key). The import's check runs the draft checks, lists each script as an item (keep or replace when the key exists) and checks the rules' script actions against the package's scripts. Approving the package **approves the versions it carries** (source AppPackage, approver the administrator who approved the package; decision 2); a package's script cannot act as tenant administrator.

Every run is audited (`scripts.run` with trigger, outcome, code, duration and the ticket), as are drafts saved (`scripts.draft.saved` with the code's SHA-256 and length, role, scopes, hosts), discarded, approved (`scripts.version.approved`), switching on and off, schedule changes, secrets set and removed (names only) and the settings.

## Settings

- Tenant (`scripts.settings`, `scripts.approve` to change): `selfApproval` (off), `runsPerMinute` (1–600, default 60).
- Installation: `Scripts:RunnerUrl` (default `http://script-runner:8080/`), `Scripts:RunnerToken` (`ZELVO_SCRIPT_RUNNER_TOKEN`, at least 32 characters; without it no script runs: `runner-not-configured`), `Scripts:Network:*` (outgoing-request policy of `zelvo.http`), `Scripts:RetryDelays`, `Scripts:RunRetention`; the runner's `ScriptRunner:Token`, `ScriptRunner:ApiUrl`, `ScriptRunner:MaxConcurrentRuns`. The development Compose allows plain HTTP and the private networks so the demo can reach the directory mock; the hardened Compose and Helm keep HTTPS only.

## Licensing and permissions

Module **`m28-developer-extensions`** (`LicensedModules.DeveloperExtensions`, Phase 3 list; development, demo and test licenses include it). `scripts.manage` (Settings → Scripts) and `scripts.approve` (approve versions, change the settings) for tenant administrators; neither for integrations. People who build workflow rules see the scripts through `GET /script-choices` (`workflows.manage`).

## Demo

Seeder `x1-scripts`: in each organisation the approved script **Employee directory lookup** / «البحث في دليل الموظفين», which asks the fictional directory (`deploy/compose/directory-mock`, network alias `directory.demo.zelvo.test:8099`) about a new incident's requester; the rule "Look up new requesters in the staff directory" runs it on every new incident, fills the form's employee number and writes the department and cost centre in a note; and one earlier test run. No secret is stored at seeding (the seeding step has no key store); the script reads `DIRECTORY_TOKEN` when an administrator sets one, and the mock accepts any token.

## Not done here

Virtual agent actions are wired in V2 (an action of kind Script runs the approved version with the trigger `Action`, the person's answers as inputs and `personEmail`, `personName`, `personPhone` and `personEmployeeId` filled from the person; see `virtual-agent.md`), and signed connector packages carrying scripts come with X3. A full `make demo` was not run in this environment (image builds cannot reach NuGet from inside Docker here); CI's demo and hardened-install jobs run them. Tested here: `ScriptApiTests` and `ScriptEngineTests` against PostgreSQL with the engine in process calling back into the API, the web component tests, both Compose files' configuration, the Helm chart's render and security check, and the runner as a container with the hardening flags (token required, limits, read-only file system, non-root, no route out of its internal network).
