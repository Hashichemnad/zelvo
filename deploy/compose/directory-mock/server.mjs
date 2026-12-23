// Development and demo directory mock (Compose only, task X1). A fictional staff directory for the
// demo script "Employee directory lookup", which calls it through zelvo.http:
//   GET /people?email=<address>   (Authorization: Bearer <any token>) → { email, employeeNumber, department, costCentre, manager }
//   POST /employees/<number>/password-reset {"email": …} → { status, sentTo } (task V2's demo action; sends nothing)
//   POST /servers/<host>/temporary-files/clear → { host, freedGb, freePercent } (task R1's demo runbook; deletes nothing)
//   GET /healthz
// Answers for every address with made-up, stable values; no real data. Never part of an installation.
import { createServer } from "node:http";
import { createHash } from "node:crypto";

const port = Number(process.env.PORT ?? 8099);
const departments = [
  { en: "Customer Happiness", ar: "إسعاد المتعاملين", costCentre: "CC-1100" },
  { en: "Information Technology", ar: "تقنية المعلومات", costCentre: "CC-2200" },
  { en: "Finance", ar: "المالية", costCentre: "CC-3300" },
  { en: "Facilities", ar: "المرافق", costCentre: "CC-4400" },
];

const json = (res, status, body) => {
  res.writeHead(status, { "content-type": "application/json" });
  res.end(JSON.stringify(body));
};

createServer((req, res) => {
  const url = new URL(req.url ?? "/", `http://localhost:${port}`);
  if (url.pathname === "/healthz") return json(res, 200, { ok: true });
  const clear = /^\/servers\/([^/]{1,200})\/temporary-files\/clear$/.exec(url.pathname);
  if (req.method === "POST" && clear) {
    req.resume();
    const host = decodeURIComponent(clear[1]);
    const seed = createHash("sha256").update(host).digest();
    return json(res, 200, { host, freedGb: 12 + (seed[0] % 20), freePercent: 30 + (seed[1] % 25) });
  }
  const reset = /^\/employees\/([A-Za-z0-9-]{1,40})\/password-reset$/.exec(url.pathname);
  if (req.method === "POST" && reset) {
    let body = "";
    req.on("data", (chunk) => { body += chunk; if (body.length > 10_000) req.destroy(); });
    req.on("end", () => {
      let email = "";
      try { email = String(JSON.parse(body || "{}").email ?? ""); } catch { /* not JSON */ }
      const [name, domain] = email.split("@");
      json(res, 200, { status: "sent", employee: reset[1], sentTo: domain ? `${name.slice(0, 1)}•••@${domain}` : "your work email" });
    });
    return;
  }
  if (req.method !== "GET" || url.pathname !== "/people") return json(res, 404, { error: "not-found" });
  if (!/^Bearer \S+$/.test(req.headers.authorization ?? "")) return json(res, 401, { error: "token-required" });
  const email = (url.searchParams.get("email") ?? "").trim().toLowerCase();
  if (!email.includes("@")) return json(res, 400, { error: "email-required" });
  const hash = createHash("sha256").update(email).digest();
  const department = departments[hash[0] % departments.length];
  json(res, 200, {
    email,
    employeeNumber: `E-${String(hash.readUInt16BE(1)).padStart(5, "0")}`,
    department: department.en,
    departmentAr: department.ar,
    costCentre: department.costCentre,
    manager: `manager.${department.costCentre.toLowerCase()}@${email.split("@")[1]}`,
  });
}).listen(port, () => console.log(`directory mock on ${port}`));
