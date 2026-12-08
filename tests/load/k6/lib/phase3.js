// Phase 3 load (task L2): alert intake (module 22, decision 13 of the Phase 3 plan), the public
// status page under visitor load (module 26) and script runs (module 28). See tests/load/README.md.
import http from "k6/http";
import { check } from "k6";
import { apiUrl, config, tenant, webOrigin, webUrl } from "./common.js";

/** What provisioning wrote for Phase 3 (older load.json files have none; the scripts then stop). */
export const alertsConfig = () => config().alerts;
export const scriptsConfig = () => config().scripts;

/**
 * The alert stream: HOSTS hosts (`<prefix>-alert-host-001` …), each with KEYS_PER_HOST alert keys that
 * fire again and again. Host names match no configuration item, so the event engine groups each
 * host's alerts by host (decision 10): after the run every host has exactly one alert group, and
 * every key exactly one alert whose count grew with each repeat (deduplication). The run's prefix
 * keeps runs apart.
 */
export const hosts = () => Number(__ENV.HOSTS || 50);
export const keysPerHost = () => Number(__ENV.KEYS_PER_HOST || 10);
export const hostName = (h, prefix) => `${prefix}-alert-host-${String(h + 1).padStart(3, "0")}`;
const severities = ["critical", "high", "medium", "low", "info"];

/** One batch of `size` alerts (the events API takes up to 500 a call) from the stream position `n`. */
export function alertBatch(n, size, prefix) {
  const alerts = [];
  for (let i = 0; i < size; i++) {
    const position = n * size + i;
    const h = position % hosts();
    const host = hostName(h, prefix);
    const k = Math.floor(position / hosts()) % keysPerHost();
    alerts.push({
      key: `${host}/check-${k}`,
      status: "firing",
      summary: `Load test: check ${k} failing on ${host}`,
      description: "Sent by tests/load/k6/alerts.js (task L2).",
      severity: severities[k % severities.length],
      host,
      labels: { loadtest: prefix, check: `check-${k}` },
    });
  }
  return alerts;
}

/** Sends alerts with the provisioned events key (events.write). */
export function sendAlerts(alerts, name) {
  const { sourceId, key } = alertsConfig();
  const response = http.post(`${apiUrl()}/api/v1/events/alerts`, JSON.stringify({ sourceId, alerts }), {
    headers: { "X-Api-Key": key.key, "X-Zelvo-Tenant": tenant(), "Content-Type": "application/json", Accept: "application/json" },
    tags: { name, via: "api" },
  });
  check(response, { [`${name} accepted`]: (r) => r.status === 202 });
  return response;
}

/** The event console's groups (events.read), all states, page by page. */
export function alertGroups() {
  const { key } = alertsConfig();
  const groups = [];
  for (let page = 1; page <= 200; page++) {
    const response = http.get(`${apiUrl()}/api/v1/alert-groups?state=all&page=${page}&pageSize=100`, {
      headers: { "X-Api-Key": key.key, "X-Zelvo-Tenant": tenant(), Accept: "application/json" },
      tags: { name: "alert-groups", via: "api" },
    });
    if (response.status !== 200) break;
    const body = response.json();
    groups.push(...body.items);
    if (body.items.length < 100) break;
  }
  return groups;
}

/** The public status page's addresses: the page in both languages, its JSON and feed, and the API's summary. */
export const statusEndpoints = ["status-page-en", "status-page-ar", "status-json", "status-atom", "public-status-api"];

export function statusCall(name) {
  const headers = { Accept: name.startsWith("status-page") ? "text/html" : "application/json" };
  const host = __ENV.STATUS_HOST;
  if (host) headers.Host = host;
  let url;
  switch (name) {
    case "status-page-en":
      url = `${webUrl()}/en/status`;
      break;
    case "status-page-ar":
      url = `${webUrl()}/ar/status`;
      break;
    case "status-json":
      url = `${webUrl()}/status.json`;
      break;
    case "status-atom":
      url = `${webUrl()}/status.atom`;
      headers.Accept = "application/atom+xml";
      break;
    default:
      url = `${apiUrl()}/api/v1/public/status`;
      headers["X-Zelvo-Tenant"] = tenant();
  }
  const response = http.get(url, { headers, tags: { name, via: "visitor" } });
  check(response, { [`${name} answered`]: (r) => r.status === 200 });
  return response;
}

/** "Run now" of the provisioned echo script as the administrator (scripts.manage is for people only). */
export function runScript(text) {
  const { scriptId, admin } = scriptsConfig();
  const response = http.post(`${webUrl()}/bff/api/v1/scripts/${scriptId}/run`, JSON.stringify({ input: { text } }), {
    headers: { Cookie: admin.cookie, "X-CSRF-Token": admin.csrf, Origin: webOrigin(), "Content-Type": "application/json", Accept: "application/json" },
    tags: { name: "script-run", via: "web" },
  });
  check(response, {
    "script-run succeeded": (r) => r.status === 200 && r.json("status") === "Succeeded",
  });
  return response;
}
