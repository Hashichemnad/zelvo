// Task L2: the public status page under visitor load (module 26). During an outage everybody opens
// the status page at once: visitors without a session read the page in English and Arabic, its JSON
// summary and Atom feed (through the web app) and the API's public summary, at a constant arrival
// rate, with p95 under 200 ms for each. The summary is kept 30 seconds per tenant
// (StatusPageCache), so this measures the cached path and the web app's rendering.
//
//   k6 run tests/load/k6/status-page.js                      (200 requests a second, 10 minutes)
//   k6 run -e VISITORS_PER_SECOND=1000 -e DURATION=15m tests/load/k6/status-page.js
//   k6 run -e STATUS_HOST=status.example.ae tests/load/k6/status-page.js   (the page's own host)
//
// Needs only the addresses and the tenant from load.json (no credentials); provisioning with
// LOAD_PHASE3 on turns the page on. Visitors are limited per client address by the web app and
// the API (rate limits): run the load generator from addresses listed as trusted proxies, or raise
// the limits with compose.load.yaml, as for the other scripts.
import { fail } from "k6";
import { config, errorRateTarget, p95TargetMs } from "./lib/common.js";
import { statusCall, statusEndpoints } from "./lib/phase3.js";

const perSecond = Number(__ENV.VISITORS_PER_SECOND || 200);
const duration = __ENV.DURATION || "10m";

const thresholds = {
  "http_req_duration{via:visitor}": [`p(95)<${p95TargetMs}`],
  "http_req_failed{via:visitor}": [`rate<${errorRateTarget}`],
};
for (const name of statusEndpoints) thresholds[`http_req_duration{name:${name}}`] = [`p(95)<${p95TargetMs}`];

export const options = {
  scenarios: {
    visitors: {
      executor: "constant-arrival-rate",
      rate: perSecond,
      timeUnit: "1s",
      duration,
      preAllocatedVUs: Number(__ENV.VUS || 200),
      maxVUs: Number(__ENV.MAX_VUS || 2000),
    },
  },
  thresholds,
  summaryTrendStats: ["avg", "med", "p(90)", "p(95)", "p(99)", "max"],
};

/** Most visitors read the page; fewer its feed, JSON or the API. */
const mix = ["status-page-en", "status-page-en", "status-page-ar", "status-page-ar", "status-json", "status-atom", "public-status-api"];

export function setup() {
  if (!config().statusPage) fail("load.json says the status page was not turned on: provision with LOAD_PHASE3 on (tests/load/README.md)");
}

export default function () {
  statusCall(mix[Math.floor(Math.random() * mix.length)]);
}
