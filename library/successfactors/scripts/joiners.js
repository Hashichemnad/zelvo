// SAP SuccessFactors joiners and leavers (Zelvo library package "successfactors").
// Reads Employee Central's job records that start today or end today and sends each person to
// Zelvo as a proactive event of the service the administrator chose. A person is matched by email;
// each record is sent once (its id is the event's reference).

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

function people(input, filter, auth) {
  const url = `https://${input.apiHost}/odata/v2/EmpJob?$format=json&$select=userId,startDate,endDate,employmentNav/personNav/emailNav/emailAddress&$expand=employmentNav/personNav/emailNav&$filter=${encodeURIComponent(filter)}`;
  const answer = zelvo.http.get(url, { Authorization: auth, Accept: "application/json" });
  if (!answer.ok) throw new Error(`SuccessFactors answered ${answer.status}`);
  return JSON.parse(answer.body).d?.results ?? [];
}

function emailOf(record) {
  const emails = record.employmentNav?.personNav?.emailNav?.results ?? [];
  return emails[0]?.emailAddress ?? null;
}

function run(input) {
  const password = zelvo.secrets.get("password");
  if (!password) throw new Error("The package's password is not set.");
  const auth = "Basic " + base64(`${input.user}@${input.companyId}:${password}`);
  const today = new Date().toISOString().slice(0, 10);
  let sent = 0;
  for (const record of people(input, `startDate eq datetime'${today}T00:00:00'`, auth)) {
    const email = emailOf(record);
    if (email) sent += send(input.joinerService, `sf-join-${record.userId}-${today}`, email, today);
  }
  if (input.leaverService) {
    for (const record of people(input, `endDate eq datetime'${today}T00:00:00'`, auth)) {
      const email = emailOf(record);
      if (email) sent += send(input.leaverService, `sf-leave-${record.userId}-${today}`, email, today);
    }
  }
  zelvo.log.info("Proactive events sent", sent);
  return { sent };
}
