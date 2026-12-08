// Task L2: alert intake (module 22; decision 13 of the Phase 3 plan). 100 alerts a second for 10
// minutes per tenant on the Small server, 500 a second on Medium, through the events API with the
// intake's p95 under 200 ms; afterwards the grouping is checked: every host of the stream has
// exactly one alert group and every alert key exactly one alert (deduplicated), none lost.
//
//   k6 run tests/load/k6/alerts.js                                   (Small: 100 a second)
//   k6 run -e ALERTS_PER_SECOND=500 tests/load/k6/alerts.js          (Medium)
//   k6 run -e ALERTS_PER_SECOND=100 -e BATCH=10 -e DURATION=10m -e HOSTS=50 -e KEYS_PER_HOST=10 tests/load/k6/alerts.js
//
// BATCH alerts go in one call (monitoring tools send a few at a time; the API takes up to 500), so
// ALERTS_PER_SECOND / BATCH calls a second. Each run's hosts carry the run's own prefix (RUN_ID, else
// the start time), so earlier runs' groups never count. Within the first HOSTS × KEYS_PER_HOST
// alerts every key fires once; from then on every alert repeats a key, as monitoring tools do.
import { check, fail } from "k6";
import exec from "k6/execution";
import { p95TargetMs, errorRateTarget } from "./lib/common.js";
import { alertBatch, alertGroups, alertsConfig, hostName, hosts, keysPerHost, sendAlerts } from "./lib/phase3.js";

const perSecond = Number(__ENV.ALERTS_PER_SECOND || 100);
const batch = Number(__ENV.BATCH || 10);
const duration = __ENV.DURATION || "10m";
const calls = Math.max(1, Math.round(perSecond / batch));

export const options = {
  scenarios: {
    alerts: {
      executor: "constant-arrival-rate",
      rate: calls,
      timeUnit: "1s",
      duration,
      preAllocatedVUs: Number(__ENV.VUS || 50),
      maxVUs: Number(__ENV.MAX_VUS || 300),
    },
  },
  thresholds: {
    "http_req_duration{name:alert-intake}": [`p(95)<${p95TargetMs}`],
    "http_req_failed{name:alert-intake}": [`rate<${errorRateTarget}`],
    "checks{check:every host has one alert group}": ["rate==1"],
    "checks{check:every key is one alert, none lost}": ["rate==1"],
  },
  summaryTrendStats: ["avg", "med", "p(90)", "p(95)", "p(99)", "max"],
};

export function setup() {
  if (!alertsConfig()) fail("load.json has no alerts: provision with LOAD_PHASE3 on (tests/load/README.md)");
  return { prefix: __ENV.RUN_ID || `lt${Date.now().toString(36)}` };
}

export default function (data) {
  // The iteration number across all virtual users: consecutive positions in the stream.
  sendAlerts(alertBatch(exec.scenario.iterationInTest, batch, data.prefix), "alert-intake");
}

/** After the stream: one group per host, one alert per key, with every repeat counted. */
export function teardown(data) {
  const prefix = `${data.prefix}-alert-host-`;
  const groups = alertGroups().filter((g) => (g.host || "").startsWith(prefix));
  const perHost = {};
  for (const group of groups) {
    perHost[group.host] = perHost[group.host] || [];
    perHost[group.host].push(group);
  }
  let grouped = true;
  let complete = true;
  const problems = [];
  for (let h = 0; h < hosts(); h++) {
    const name = hostName(h, data.prefix);
    const mine = perHost[name] || [];
    const open = mine.filter((g) => g.state !== "Cleared");
    if (open.length !== 1) {
      grouped = false;
      problems.push(`${name}: ${open.length} open groups`);
      continue;
    }
    if (open[0].alertCount !== keysPerHost()) {
      complete = false;
      problems.push(`${name}: ${open[0].alertCount} alerts, expected ${keysPerHost()}`);
    }
  }
  if (problems.length) console.error(`grouping problems (first 20):\n${problems.slice(0, 20).join("\n")}`);
  check(null, { "every host has one alert group": () => grouped });
  check(null, { "every key is one alert, none lost": () => complete });
}
