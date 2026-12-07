// Development and demo stand-in (task L2) for the web server in a DMZ that receives the status
// page's static copy (task N4, StatusPage:Snapshot with Target Http): Zelvo's status job PUTs the
// files below /<tenant>/, and this serves them back (GET), so the copy can be looked at on
// http://localhost:8093/<tenant>/en/index.html and checked by the WCAG audit. Files are kept in
// memory only. Never part of an installation.
import { createServer } from "node:http";

const port = Number(process.env.PORT ?? 8093);
const files = new Map();
const maxSize = 2_000_000;

createServer((request, response) => {
  const url = new URL(request.url ?? "/", "http://localhost");
  const path = decodeURIComponent(url.pathname);
  if (request.method === "GET" && path === "/healthz") {
    response.writeHead(200, { "content-type": "text/plain" }).end("ok");
    return;
  }
  if (path.includes("..") || !/^\/[a-z0-9-]+\/[A-Za-z0-9._/-]+$/.test(path)) {
    response.writeHead(400).end();
    return;
  }
  if (request.method === "PUT") {
    const chunks = [];
    let size = 0;
    request.on("data", (chunk) => {
      size += chunk.length;
      if (size <= maxSize) chunks.push(chunk);
    });
    request.on("end", () => {
      if (size > maxSize) {
        response.writeHead(413).end();
        return;
      }
      files.set(path, { type: request.headers["content-type"] ?? "application/octet-stream", body: Buffer.concat(chunks), at: new Date().toISOString() });
      response.writeHead(204).end();
    });
    return;
  }
  if (request.method === "GET" || request.method === "HEAD") {
    const file = files.get(path);
    if (!file) {
      response.writeHead(404, { "content-type": "text/plain" }).end("not published yet");
      return;
    }
    response.writeHead(200, { "content-type": file.type, "last-modified": new Date(file.at).toUTCString(), "cache-control": "no-store" });
    response.end(request.method === "HEAD" ? undefined : file.body);
    return;
  }
  response.writeHead(405).end();
}).listen(port, () => console.log(`status mirror on ${port}`));
