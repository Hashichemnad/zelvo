// Development and demo automation platform (Compose only, tasks R1 and R3). Behaves like the parts of
// Ansible Automation Platform's / AWX's REST API that runbooks use; it changes nothing anywhere:
//   POST /api/v2/job_templates/<id>/launch/  { extra_vars: { host, service } } → 201 { job, status }
//   GET  /api/v2/jobs/<job>/                 → { id, name, status, elapsed }
//   GET  /api/v2/jobs/<job>/stdout/?format=json → { content }
//   GET  /servers/<host>/health?service=<name>  → { host, service, status, freePercent }
//   GET  /healthz
// Jobs go pending → running → successful in about eight seconds; one for a host whose name holds
// "unreachable" fails, so rollbacks can be tried. Kept in memory. Never part of an installation.
import { createServer } from "node:http";

const port = Number(process.env.PORT ?? 8100);
const templates = { 7: "Restart a service", 8: "Start a service" };
const jobs = new Map();
let nextJob = 1000;

const json = (res, status, body) => {
  res.writeHead(status, { "content-type": "application/json" });
  res.end(JSON.stringify(body));
};

function statusOf(job) {
  const age = Date.now() - job.startedAt;
  if (age < 2000) return "pending";
  if (age < 8000) return "running";
  return job.host.includes("unreachable") ? "failed" : "successful";
}

function outputOf(job) {
  const lines = [`PLAY [${job.name}] ****`, "", `TASK [${job.name}: ${job.service}] ****`];
  const status = statusOf(job);
  if (status === "successful") lines.push(`changed: [${job.host}]`, "", "PLAY RECAP ****", `${job.host} : ok=2 changed=1 unreachable=0 failed=0`);
  if (status === "failed") lines.push(`fatal: [${job.host}]: UNREACHABLE! => {"msg": "Connection timed out"}`, "", "PLAY RECAP ****", `${job.host} : ok=0 changed=0 unreachable=1 failed=0`);
  return lines.join("\n");
}

createServer((req, res) => {
  const url = new URL(req.url ?? "/", `http://localhost:${port}`);
  if (url.pathname === "/healthz") return json(res, 200, { ok: true });
  const launch = /^\/api\/v2\/job_templates\/(\d{1,6})\/launch\/$/.exec(url.pathname);
  if (req.method === "POST" && launch) {
    const name = templates[launch[1]];
    if (!name) return json(res, 404, { detail: "Not found." });
    let body = "";
    req.on("data", (chunk) => { body += chunk; if (body.length > 10_000) req.destroy(); });
    req.on("end", () => {
      let vars = {};
      try { vars = JSON.parse(body || "{}").extra_vars ?? {}; } catch { return json(res, 400, { detail: "JSON parse error." }); }
      const id = nextJob++;
      jobs.set(id, { id, name, host: String(vars.host ?? "").slice(0, 200), service: String(vars.service ?? "web").slice(0, 100), startedAt: Date.now() });
      if (jobs.size > 500) jobs.delete(jobs.keys().next().value);
      json(res, 201, { job: id, id, name, status: "pending" });
    });
    return;
  }
  if (req.method !== "GET") return json(res, 405, { detail: "Method not allowed." });
  const health = /^\/servers\/([^/]{1,200})\/health$/.exec(url.pathname);
  if (health) return json(res, 200, { host: decodeURIComponent(health[1]), service: url.searchParams.get("service") ?? "web", status: "healthy", freePercent: 41 });
  const read = /^\/api\/v2\/jobs\/(\d{1,9})\/(stdout\/)?$/.exec(url.pathname);
  const job = read ? jobs.get(Number(read[1])) : undefined;
  if (!job) return json(res, 404, { detail: "Not found." });
  if (read[2]) return json(res, 200, { range: { start: 0 }, content: outputOf(job) });
  return json(res, 200, { id: job.id, name: job.name, status: statusOf(job), elapsed: Math.min(8, Math.round((Date.now() - job.startedAt) / 1000)) });
}).listen(port, () => console.log(`automation mock on ${port}`));
