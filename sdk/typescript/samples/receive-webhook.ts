// Receive Zelvo's webhooks and check each signature first (task X2).
//   ZELVO_WEBHOOK_SECRET=whsec_... node dist-test/samples/receive-webhook.js 8090
import { createServer } from "node:http";
import { verifyWebhook, webhookHeaders } from "../src/index.js";

const secret = process.env.ZELVO_WEBHOOK_SECRET!;
const port = Number(process.argv[2] ?? 8090);
createServer((req, res) => {
  let body = "";
  req.on("data", (chunk: Buffer) => (body += chunk.toString("utf8")));
  req.on("end", async () => {
    const genuine = await verifyWebhook(secret, webhookHeaders(req.headers), body);
    res.writeHead(genuine ? 200 : 401).end();
    // Only the event's name and size, with line breaks removed: a sender must not be able to forge log lines.
    const event = String(req.headers["zelvo-event"] ?? "").replace(/[\r\n]/g, "");
    console.log(genuine ? `${event}: ${Buffer.byteLength(body)} bytes` : "Refused a delivery whose signature does not match.");
  });
}).listen(port, () => console.log(`Waiting for webhooks on http://localhost:${port}/ (put HTTPS in front of it for a real installation).`));
