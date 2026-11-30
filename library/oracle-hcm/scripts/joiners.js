// Oracle HCM Cloud joiners and leavers (Zelvo library package "oracle-hcm").
// Reads the workers whose work relationship starts or ends today (HCM REST API "workers") and
// sends each to Zelvo as a proactive event of the service the administrator chose, matched by
// email; each record is sent once (its id is the event's reference).

function base64(text) {
  const chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
  const bytes = [];
  for (const ch of text) {
    const c = ch.codePointAt(0);
    if (c < 0x80) bytes.push(c);
    else if (c < 0x800) bytes.push(0xc0 | (c >> 6), 0x80 | (c & 63));
    else if (c < 0x10000) bytes.push(0xe0 | (c >> 12), 0x80 | ((c >> 6) & 63), 0x80 | (c & 63));
    else bytes.push(0xf0 | (c >> 18), 0x80 | ((c >> 12) & 63), 0x80 | ((c >> 6) & 63), 0x80 | (c & 63));
  }
  let out = "";
  for (let i = 0; i < bytes.length; i += 3) {
    const n = (bytes[i] << 16) | ((bytes[i + 1] ?? 0) << 8) | (bytes[i + 2] ?? 0);
    out += chars[(n >> 18) & 63] + chars[(n >> 12) & 63] + (i + 1 < bytes.length ? chars[(n >> 6) & 63] : "=") + (i + 2 < bytes.length ? chars[n & 63] : "=");
  }
  return out;
}

function send(target, reference, email, date) {
  const [service, trigger] = target.split(":");
  const answer = zelvo.api.post("/proactive/events", { service, trigger, personEmail: email, reference, date });
  if (!answer.ok && answer.status !== 409) zelvo.log.warn("Proactive event refused", answer.status, reference);
  return answer.ok ? 1 : 0;
}

function workers(input, query, auth) {
  const url = `https://${input.host}/hcmRestApi/resources/11.13.18.05/workers?onlyData=true&expand=emails,workRelationships&limit=200&q=${encodeURIComponent(query)}`;
  const answer = zelvo.http.get(url, { Authorization: auth, Accept: "application/json" });
  if (!answer.ok) throw new Error(`Oracle HCM answered ${answer.status}`);
  return JSON.parse(answer.body).items ?? [];
}

function run(input) {
  const password = zelvo.secrets.get("password");
  if (!password) throw new Error("The package's password is not set.");
  const auth = "Basic " + base64(`${input.user}:${password}`);
  const today = new Date().toISOString().slice(0, 10);
  let sent = 0;
  for (const worker of workers(input, `workRelationships.StartDate='${today}'`, auth)) {
    const email = worker.emails?.[0]?.EmailAddress;
    if (email) sent += send(input.joinerService, `hcm-join-${worker.PersonId}-${today}`, email, today);
  }
  if (input.leaverService) {
    for (const worker of workers(input, `workRelationships.TerminationDate='${today}'`, auth)) {
      const email = worker.emails?.[0]?.EmailAddress;
      if (email) sent += send(input.leaverService, `hcm-leave-${worker.PersonId}-${today}`, email, today);
    }
  }
  zelvo.log.info("Proactive events sent", sent);
  return { sent };
}
