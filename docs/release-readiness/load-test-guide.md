# Load-test guide (tasks F7, L1 and L2)

Step-by-step instructions for running Zelvo's load tests on a dedicated test server and judging the results against the performance targets. The scripts and what they do are described in `tests/load/README.md`; this guide is the runbook around them.

**Targets** (`docs/requirements.md`, non-functional requirements; the CMDB size from `docs/phase2-build-plan.md`):

| Target | Measured by | Passes when |
| --- | --- | --- |
| API under 200 ms at the 95th percentile | `tests/load/k6/api-latency.js` | p95 of every endpoint and of all calls under 200 ms; failed requests under 1 % |
| 1,000 concurrent agents per tenant | `tests/load/k6/agents.js` with `tests/load/live/live-connections.mjs` | the same p95 and error rate with 1,000 agents working at once; at least 990 of 1,000 live-update connections open while holding, connecting in under 1 s at p95 |
| CMDB size (Phase 2 plan, decision 12): 50,000 configuration items per tenant on Small, 500,000 on Medium | Runs A to C with 50,000 items, D and E with 500,000 (`tests/load/cmdb/provision-cmdb.mjs` fills the CMDB) | the problem, change and CMDB endpoints meet the same p95 and error rate as the rest with that many items |
| Alert intake (Phase 3 plan, decision 13): 100 alerts a second for 10 minutes per tenant on Small, 500 a second on Medium | `tests/load/k6/alerts.js` (runs F and G) | p95 of `alert-intake` under 200 ms, failed requests under 1 %, and both grouping checks at 100 % (one group per host, one alert per key) |
| Public status page under visitor load (module 26) | `tests/load/k6/status-page.js` (run H) | p95 of each status endpoint under 200 ms at 200 visitors a second; failed requests under 1 % |
| Script runs (module 28) | `tests/load/k6/scripts.js` (run I) | p95 of `script-run` under 1 s at 5 runs a second, no failed run |
| Server sizing is right | All runs, with Grafana | the published sizes (table below) carry their number of agents within the targets |

## 1. What to run, on which hardware

The published sizes (`docs/requirements.md`, "Server sizing") rate the **Small** server for **up to 50 agents**. The 1,000-agent target applies to a tenant on a larger installation. So the runs are:

| Run | Server | Load | Proves |
| --- | --- | --- | --- |
| A. API latency | Small | `api-latency.js`, `RATE=50` (about 300 requests a second) for 10 minutes | the API itself stays under 200 ms at p95 |
| B. Rated agents | Small | `agents.js`, `AGENTS=50`, with 50 live connections | the Small server carries its rated 50 agents |
| C. Small ceiling | Small | `agents.js` at 100, 200, 400 and 800 agents, one run each | how far the Small server goes before p95 crosses 200 ms; confirms or corrects the sizing table |
| D. 1,000 agents | Large test server (below) | `agents.js`, `AGENTS=1000`, with 1,000 live connections | the 1,000-agent target |
| E. Medium CMDB | Large test server | `api-latency.js` as in run A, with 500,000 configuration items | the API stays under 200 ms at p95 with a Medium installation's CMDB |
| F. Alert intake, Small | Small | `alerts.js`, `ALERTS_PER_SECOND=100` for 10 minutes | the Small server takes decision 13's alert rate with correct grouping |
| G. Alert intake, Medium | Large test server | `alerts.js`, `ALERTS_PER_SECOND=500` for 10 minutes | the Medium target (single-server result until the Helm chart has run on a cluster) |
| H. Status page | Small | `status-page.js`, `VISITORS_PER_SECOND=200` for 10 minutes, then 1,000 a second for the ceiling | visitors reading the page during an outage do not slow it down |
| I. Script runs | Small | `scripts.js`, `RUNS_PER_SECOND=5`, then 10 (the tenant's most) | the script runner keeps up with the runs a tenant may start |

Since task L1 both scripts also send rounds on problems, changes and the CMDB (see `tests/load/README.md`). Runs A to C run with **50,000 configuration items** in the tenant (the Small target), runs D and E with **500,000** (the Medium target), so the large test server is provisioned once with 500,000.

**The Small test server** (the published minimum):

- 8 vCPU, 32 GB RAM, 500 GB SSD (local NVMe or provisioned-IOPS block storage, not burstable disks).
- Ubuntu Server 24.04 LTS, Docker Engine 27 or newer with the Compose plugin.
- Dedicated: no other workloads, no CPU credits or burst limits (avoid "burstable" cloud instance types).
- A UAE cloud region or the customer's data centre, as a customer would host it.

**The large test server for run D.** Medium and Large installations run on Kubernetes (task F6), and the Helm chart has not yet run on a real cluster. Until it has, run D on **one server of 32 vCPU and 128 GB RAM** with the same Compose installation and record that it is a single-server result. Repeat D on a Medium cluster (3 application nodes of 8 vCPU and 16 GB, a database server of 8 vCPU, 64 GB and 1 TB SSD) once the chart has been tried, and publish those figures.

**The load generator** is a separate machine on the same private network (under 1 ms round trip, 1 Gbit/s or more):

- Runs A to C: 4 vCPU, 8 GB RAM.
- Run D: 8 vCPU, 16 GB RAM (k6 needs a few MB per virtual agent; the live-connection script about 1 GB for 1,000 connections).
- k6 2.4.0 (the version CI uses; binary or the `grafana/k6:2.4.0` image), Node.js 24 LTS, Git.

Running the generator on the test server itself makes the results worse than reality (it takes CPU from Zelvo), so do it only for a smoke run.

## 2. Which installation is measured

The load tests run on the **development Compose installation** (`make up`), with the provisioning script's development users. The hardened install (F6) has no development users: since task M2 it creates only the first tenant administrator (`ZELVO_FIRST_ADMIN_EMAIL` and the one-time setup link), and the provisioning script still expects the development users of each persona, so provisioning runs on the development Compose installation.

What differs from a customer's hardened install, and what that means for the results:

| Difference | Effect on the results |
| --- | --- |
| Images built from source (Release build, not obfuscated) | None expected: CI checks that the obfuscated API behaves the same (`scripts/check-obfuscation.sh`). |
| No CPU and memory limits per service | Slightly optimistic: services may use the whole server. Run C shows the margin. |
| No TLS between the services and PostgreSQL and Valkey (hardened installs use TLS 1.3 for both) | Slightly optimistic: TLS adds a little CPU per new connection; connections are pooled. |
| `ASPNETCORE_ENVIRONMENT=Development` (detailed errors, OpenAPI on) | None on timings measured so far. |

To compare with a hardened install, create the persona users there by hand (Settings → Users, from the first administrator of task M2), repeat run B and compare. A difference over 10 % at p95 goes into the release-readiness report.

## 3. Prepare the test server

All commands run on the test server as a user in the `docker` group, unless marked as on the load generator.

1. Check out the commit being released (the tag, or the commit of the release candidate), so the result belongs to a known version:

   ```bash
   git clone https://github.com/Hashichemnad/zelvo.git && cd zelvo && git checkout <release tag or commit>
   ```

2. Start the installation. The first start builds the images and takes 15 to 30 minutes:

   ```bash
   make up
   ```

3. Apply the load-test settings (the raised per-person rate limit; see `tests/load/compose.load.yaml`) and publish the API and web app on the private network address only (`tests/load/compose.load-network.yaml`; replace `10.0.0.5` with the test server's private address):

   ```bash
   ZELVO_LOAD_BIND=10.0.0.5 docker compose -f deploy/compose/compose.yaml -f tests/load/compose.load.yaml -f tests/load/compose.load-network.yaml up -d api web
   ```

   Docker-published ports are not filtered by `ufw`. Use an address that only the private network reaches, or a cloud security group that admits only the load generator to ports 18080 and 13000.

4. Check that everything is healthy and that Grafana is up (`http://127.0.0.1:3001` on the server; reach it with an SSH tunnel: `ssh -L 3001:127.0.0.1:3001 <test server>`):

   ```bash
   docker compose -f deploy/compose/compose.yaml ps --format '{{.Service}} {{.Health}}'
   ```

5. Provision the load-test credentials, sample incidents, problems and changes (Node.js 24 and Playwright's Chromium on the test server, because the development users sign in through `localhost`). Raise `LOAD_INCIDENTS` to 5000 for runs C to E, so lists and searches work on a realistic amount of data (it takes longer). `LOAD_PROBLEMS` (50) and `LOAD_CHANGES` (100) stay as they are:

   ```bash
   cd tests/e2e && npm ci && npx playwright install chromium && E2E_LOAD=1 LOAD_INCIDENTS=500 npx playwright test --project=load-provision
   ```

   Then fill the CMDB through the discovery API: 50,000 items on the Small server, 500,000 on the large test server. It runs from the repository's root, takes long for 500,000 (run it in `tmux`), prints each call's time and can be continued with `CMDB_FROM=<record>` if it stops:

   ```bash
   cd ../.. && mkdir -p tests/load/results && CMDB_ITEMS=50000 node tests/load/cmdb/provision-cmdb.mjs 2>&1 | tee tests/load/results/cmdb-provision.log
   ```

   It ends with a `Wrote …` line naming the number of items, the sample items and the linked problems and changes. Check the number in Zelvo too (Settings → CMDB lists the items per class). Wait until the search indexing has caught up before the first run ("Search indexing" on the Grafana dashboard back at 0, or Settings → Search without pending updates), since 50,000 new items each send a search document.

   This writes `tests/load/.credentials/load.json` (git-ignored, mode 0600). Copy it to the load generator over SSH and to nowhere else; it holds real API keys and session cookies:

   ```bash
   scp tests/load/.credentials/load.json <load generator>:zelvo/tests/load/.credentials/load.json
   ```

6. Note the starting point for the report: the commit, `docker compose -f deploy/compose/compose.yaml images`, `nproc`, `free -g`, `df -h /var/lib/docker`, the number of incidents (`LOAD_INCIDENTS`), problems, changes and configuration items, and how long the CMDB push took (its log's last lines).

## 4. Run the tests (on the load generator)

Check out the same commit on the load generator. Set the addresses once (the test server's private address and the ports from step 3):

```bash
export API_URL=http://10.0.0.5:18080 WEB_URL=http://10.0.0.5:13000
```

The scripts send the web app's own address (`http://localhost:3000`, from `load.json`) as the `Origin` of changes, because the web proxy refuses changes from any other origin. If the web app was given another `ZELVO_APP_URL`, set `WEB_ORIGIN` to it.

**Smoke run first** (two minutes, five agents), to catch set-up mistakes before a long run:

```bash
k6 run -e AGENTS=5 -e RAMP_UP=30s -e HOLD=1m -e RAMP_DOWN=10s tests/load/k6/agents.js
```

It must end with every threshold ticked and `checks` at 100 %. A 403 `csrf-failed` means `WEB_ORIGIN` is wrong; a 429 means step 3 was skipped; a 401 means the sessions expired (provision again, step 5).

**Run A, API latency** (about 12 minutes):

```bash
mkdir -p tests/load/results && k6 run --summary-export tests/load/results/A-api-latency.json tests/load/k6/api-latency.js 2>&1 | tee tests/load/results/A-api-latency.txt
```

**Run B, rated agents** (about 35 minutes; the live connections run next to k6):

```bash
CONNECTIONS=50 RAMP_SECONDS=600 DURATION_MINUTES=22 node tests/load/live/live-connections.mjs > tests/load/results/B-live.log 2>&1 &
```

```bash
k6 run -e AGENTS=50 --summary-export tests/load/results/B-agents.json tests/load/k6/agents.js 2>&1 | tee tests/load/results/B-agents.txt
```

**Run C, the Small ceiling.** One run per step, with 10 minutes' rest between them. Stop at the first step whose p95 crosses 200 ms or whose errors pass 1 %; that step's predecessor is the measured capacity:

```bash
for agents in 100 200 400 800; do k6 run -e AGENTS=$agents -e RAMP_UP=5m -e HOLD=15m --summary-export tests/load/results/C-agents-$agents.json tests/load/k6/agents.js 2>&1 | tee tests/load/results/C-agents-$agents.txt || break; sleep 600; done
```

**Run D, 1,000 agents** (on the large test server, about 35 minutes):

```bash
node tests/load/live/live-connections.mjs > tests/load/results/D-live.log 2>&1 &
```

```bash
k6 run --summary-export tests/load/results/D-agents.json tests/load/k6/agents.js 2>&1 | tee tests/load/results/D-agents.txt
```

Wait for the live-connection script to finish too (`wait`), then check its exit code (`echo $?` straight after `wait`; 0 is a pass).

**Run E, the Medium CMDB** (on the large test server with 500,000 items, after run D, about 12 minutes):

```bash
k6 run --summary-export tests/load/results/E-api-latency.json tests/load/k6/api-latency.js 2>&1 | tee tests/load/results/E-api-latency.txt
```

**Runs F to I, Phase 3** (task L2; each on its own, about 12 minutes each, after provisioning with `LOAD_PHASE3` on, the default):

```bash
k6 run --summary-export tests/load/results/F-alerts.json tests/load/k6/alerts.js 2>&1 | tee tests/load/results/F-alerts.txt
```

```bash
k6 run -e ALERTS_PER_SECOND=500 --summary-export tests/load/results/G-alerts.json tests/load/k6/alerts.js 2>&1 | tee tests/load/results/G-alerts.txt
```

```bash
k6 run --summary-export tests/load/results/H-status-page.json tests/load/k6/status-page.js 2>&1 | tee tests/load/results/H-status-page.txt
```

```bash
k6 run --summary-export tests/load/results/I-scripts.json tests/load/k6/scripts.js 2>&1 | tee tests/load/results/I-scripts.txt
```

Run F and G each open 50 alert groups and their incidents (a new host prefix per run). The alert run's grouping checks are printed at the end of the summary; when they fail, the first 20 hosts with too many groups or too few alerts are printed above it. Between runs, resolve the load-test incidents (they are all in the source's group) so the agents' queues stay as provisioned.

While each run holds its load, take screenshots of Grafana's **Zelvo → Zelvo overview** dashboard with the time range of the run (section 6).

## 5. Read the results

**k6's exit code.** 0: every threshold held. **99**: at least one threshold failed (the run is a fail, whatever the averages say). Anything else: the run did not finish (fix and repeat).

**k6's end-of-test summary** (the `.txt` files) lists each threshold with ✓ or ✗. In the JSON summaries, a threshold's value is `true` when it **failed**. The thresholds are:

| Threshold | Meaning | Target |
| --- | --- | --- |
| `http_req_duration{name:<endpoint>}` `p(95)<200` | p95 of one endpoint, for each of `incident-queue`, `incident-open`, `incident-comments`, `incident-history`, `incident-customer`, `workspace-views`, `search`, `notifications-unread`, `comment-add`, `incident-update`; since L1 also `problem-list`, `problem-open`, `problem-incidents`, `problem-timeline`, `known-error-search`, `incident-known-errors`, `incident-problems`, `change-list`, `change-open`, `change-items`, `change-what-if`, `change-calendar`, `change-conflicts`, `ci-list`, `ci-search`, `ci-lookup`, `ci-search-index`, `ci-open`, `ci-relationships`, `ci-tickets`, `ci-impact`, `ci-map` (only when provisioning wrote problems, changes and the CMDB; `tests/load/README.md` says which call each is) | under 200 ms |
| `http_req_duration{via:api}` / `{via:web}` | p95 of all calls on that path (straight to the API, or through the web app) | under 200 ms |
| `http_req_failed{via:…}` | share of failed HTTP requests (status 400 and up, or no answer) | under 1 % |
| `checks` | share of calls that got a 2xx answer | over 99 % |

To list the p95 of every endpoint from a summary file (needs `jq`):

```bash
jq -r '.metrics | to_entries[] | select(.key | startswith("http_req_duration{")) | "\(.key)\tp95=\(.value["p(95)"] | floor) ms\tp99=\(.value["p(99)"] | floor) ms"' tests/load/results/D-agents.json
```

And the error rates:

```bash
jq -r '.metrics | to_entries[] | select(.key | startswith("http_req_failed{") or . == "checks") | "\(.key)\t\(.value.value)"' tests/load/results/D-agents.json
```

**The live connections** (`*-live.log`). Every 30 seconds a line with `open=<n>/<total>`, connects, failures, messages and the connect p95; at the end a `Done:` line. A pass needs the average open while holding at 99 % of the total or more, and a connect p95 under 1,000 ms (the script's exit code says the same). `messages` should grow during the run, because the agents' notes and changes are what the connections hear. If it stays at 0, live updates are not reaching the web proxy, even when connections stay open.

**How to judge the target.** The requirement is about the **API**, so run A (straight to the API) decides "API under 200 ms". Runs B to D go through the web app's backend-for-frontend, as browsers do, so their times include the web app's proxy; passing there is stricter than the requirement. If run A passes and a web run fails, the web app's proxy is the bottleneck, not the API.

**Client and server views.** Grafana's "API p95" panel measures inside the API (`http_server_request_duration_seconds`); k6 measures from the generator, including the network and, on the web path, the proxy. k6's figure should be the higher one by a few milliseconds on a private network. A large gap means the network or the web app adds the time.

## 6. Find the bottleneck when a run fails

Look at the Zelvo overview dashboard for the run's time range, and at the server itself (the dashboard has no CPU panel):

```bash
docker stats --no-stream > tests/load/results/<run>-docker-stats.txt
```

```bash
docker compose -f deploy/compose/compose.yaml exec postgres sh -c 'psql -U "$POSTGRES_USER" -tAc "select state, count(*) from pg_stat_activity group by state"'
```

| What you see | Likely cause | What to try |
| --- | --- | --- |
| "Latency by route (p95)": one route stands out | That endpoint's query | Its trace in Tempo (Explore → Tempo, filter by `http.route`) shows the slow database call; add an index through a migration |
| `docker stats`: `api` (or `web`) CPU near the server's limit | Not enough CPU for this load | The measured capacity is the step before; correct the sizing table |
| "Database query time (p95)" rises with load; `postgres` CPU high | PostgreSQL is the bottleneck | For Medium and Large, a separate database server is already planned |
| Many `idle in transaction` or the count stuck at the pool's maximum | Connection pool too small, or a slow transaction | Note it; the pool size (`Maximum Pool Size` in the connection string) is an installation setting |
| "Rate-limited requests" above 0 | `compose.load.yaml` not applied, or the API keys' limits | Repeat step 3 |
| "Queue depth (RabbitMQ)" or "Search indexing" falling behind | Search indexing cannot keep up | Normal during a burst; a run fails only if the queue keeps growing after the load ends |
| "Memory (working set)" of a .NET service rising without levelling off | A leak | Report it as a defect, with the dashboard screenshot |
| `ci-search`, `ci-lookup` or `ci-list` slow only with many items | The item list and picker search names with `ILIKE`, and pages with an offset | The query's trace in Tempo; a trigram index on names (through a migration) is the usual fix |
| `ci-impact`, `ci-map` or `change-what-if` slow | Impact traversal reads relationships level by level (up to 5,000 items); what-if also scores past changes | The trace shows how many queries a call makes; note the item and the depth |
| `alert-intake` slow, rising with the run | The event engine takes one tenant's alerts one call at a time (a per-tenant lock), so calls queue behind each other | The trace shows the wait before the engine; larger `BATCH` (fewer calls) is what real tools do, and the result says how many alerts a second one tenant can take |
| Grouping check fails: two groups for a host | A group cleared or its incident closed during the run (another person or rule), or the grouping window (Settings → Event rules) shorter than the gap between a host's alerts | The groups of the host in the event console; repeat with no one working on the load-test incidents |
| `status-page-*` slow only for the first seconds | The summary cache (30 seconds) was cold | Normal; the p95 over 10 minutes decides |
| `script-run` answers 503 `runner-busy` or 429 `script-rate-limited` | The rate is above the runner's 4 runs at a time or the tenant's runs a minute | Lower `RUNS_PER_SECOND`; the highest rate without them is the measured capacity |
| "Server errors" above 0 | A defect | "Warnings and errors" (or Explore → Loki, `{service_namespace="zelvo"} \| detected_level="error"`) has the exceptions |

Keep the `docker stats` output from the hold phase of each run in the results folder.

## 7. Clean up

Every time, also after a failed run:

1. Stop the live-connection script if it still runs (`kill %1`).
2. In Zelvo, sign in as the development administrator and revoke the "Load test …" API keys, also "Load test CMDB …" and "Load test alerts …" (Settings → Integrations). The "Load test discovery" and "Load test alerts" sources, their items, alert groups and incidents, the script `load-test-echo` and the script settings go with step 4.
3. Delete the credentials on both machines:

   ```bash
   rm -f tests/load/.credentials/load.json
   ```

4. Stop the installation and remove its data, so no load-test data or sessions remain:

   ```bash
   make reset
   ```

## 8. Report

Write a short release-readiness report with, for each run: the run letter, date, commit, server size (vCPU, RAM, disk type), number of agents, incidents, problems, changes and configuration items (and how long the CMDB push took), the k6 summary's p95 per endpoint and error rate, the live-connection `Done:` line, pass or fail, and the dashboard screenshots. Then:

- Update the **Server sizing** table in `docs/requirements.md` with what was measured (run C for Small, run D for 1,000 agents), with the product owner's approval.
- Record defects found as issues, with the trace or log that shows them.
- Say for the CMDB size target whether 50,000 items on Small (runs A to C) and 500,000 on the large test server (runs D and E) met it, naming any `ci-`, `problem-` or `change-` endpoint that did not; until the Helm chart has run on a Medium cluster, record that the 500,000 figures are from a single server.
- Say for the alert target whether runs F (100 a second, Small) and G (500 a second, single large server) met decision 13, with the grouping checks; and the status page's and script runner's p95 at the rates of runs H and I and where they stopped holding.
- Mark the load-test step of F7, L1 and L2 done in `CLAUDE.md`.

The k6 summaries and logs in `tests/load/results/` are git-ignored; attach them to the report instead of committing them.
