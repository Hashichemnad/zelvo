// Task L2: script runs (module 28). "Run now" of a trivial approved script ("load-test-echo",
// made by provisioning) at a constant rate through the web app as the administrator, so each call
// goes API → script-runner (its own container, at most 4 runs at a time) → API, with a fresh Jint
// engine per run, a run token and a kept run record. The tenant's runs a minute (most 600, set by
// provisioning) bounds the rate: RUNS_PER_SECOND above 10 is refused with 429 script-rate-limited.
//
//   k6 run tests/load/k6/scripts.js                                   (5 runs a second, 10 minutes)
//   k6 run -e RUNS_PER_SECOND=10 -e DURATION=15m tests/load/k6/scripts.js
//
// Target: p95 of a run under SCRIPT_P95_MS (1,000 ms by default: the script runner's queue and
// engine start-up included; the API's other endpoints keep their 200 ms target in the other
// scripts), no run failing, and the runner never answering busy at this rate.
import { fail } from "k6";
import { errorRateTarget } from "./lib/common.js";
import { runScript, scriptsConfig } from "./lib/phase3.js";

const perSecond = Number(__ENV.RUNS_PER_SECOND || 5);
const duration = __ENV.DURATION || "10m";
const p95 = Number(__ENV.SCRIPT_P95_MS || 1000);

export const options = {
  scenarios: {
    runs: {
      executor: "constant-arrival-rate",
      rate: perSecond,
      timeUnit: "1s",
      duration,
      preAllocatedVUs: Number(__ENV.VUS || 20),
      maxVUs: Number(__ENV.MAX_VUS || 100),
    },
  },
  thresholds: {
    "http_req_duration{name:script-run}": [`p(95)<${p95}`],
    "http_req_failed{name:script-run}": [`rate<${errorRateTarget}`],
    checks: [`rate>${1 - errorRateTarget}`],
  },
  summaryTrendStats: ["avg", "med", "p(90)", "p(95)", "p(99)", "max"],
};

export function setup() {
  if (!scriptsConfig()) fail("load.json has no scripts: provision with LOAD_PHASE3 on (tests/load/README.md)");
}

const words = ["printer", "VPN", "طابعة", "الشبكة", "laptop"];

export default function () {
  runScript(words[Math.floor(Math.random() * words.length)]);
}
