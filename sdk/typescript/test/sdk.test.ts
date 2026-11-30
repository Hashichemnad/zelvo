import { strict as assert } from "node:assert";
import { createHmac, randomBytes, randomUUID } from "node:crypto";
import { describe, it } from "node:test";
import { allPages, createZelvoClient, parseMcp, retryDelayMs, verifyWebhook, webhookHeaders, ZelvoApiError, ZelvoETag } from "../src/index.js";

type Answer = { status: number; body: string; headers?: Record<string, string> };

/** A server in memory: answers each request with the next queued answer and keeps what it got. */
function fakeServer(answers: Answer[]) {
  const received: { url: string; method: string; headers: Headers; body: string | null }[] = [];
  const fetcher = (async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = typeof input === "string" ? input : input instanceof URL ? input.href : input.url;
    received.push({ url, method: init?.method ?? "GET", headers: new Headers(init?.headers), body: init?.body ? String(init.body instanceof Uint8Array || init.body instanceof ArrayBuffer ? new TextDecoder().decode(init.body as ArrayBuffer) : init.body) : null });
    const answer = answers.shift() ?? { status: 500, body: "" };
    return new Response(answer.body, { status: answer.status, headers: { "content-type": "application/json", ...(answer.headers ?? {}) } });
  }) as typeof fetch;
  return { fetcher, received };
}

const page = JSON.stringify({ items: [{ id: "0191e9f4-0000-7000-8000-000000000001", number: "INC-000001", title: "Printer jam" }], page: 1, pageSize: 25, totalCount: 1 });

describe("Zelvo SDK (TypeScript)", () => {
  it("sends the key and the tenant and returns typed answers", async () => {
    const key = `zvk_${randomUUID().replaceAll("-", "")}`;
    const { fetcher, received } = fakeServer([{ status: 200, body: page }]);
    const zelvo = createZelvoClient({ baseUrl: "https://zelvo.example/", apiKey: key, tenant: "acme", fetch: fetcher });
    const result = await zelvo.v1.incidents.get({ queryParameters: { page: 1, pageSize: 25 } });
    assert.equal(result?.items?.[0]?.number, "INC-000001");
    assert.equal(received[0]!.headers.get("x-api-key"), key);
    assert.equal(received[0]!.headers.get("x-zelvo-tenant"), "acme");
    assert.match(received[0]!.url, /^https:\/\/zelvo\.example\/api\/v1\/incidents\?Page=1&PageSize=25$/);
  });

  it("turns problem details into typed errors with their code", async () => {
    const { fetcher } = fakeServer([{ status: 400, body: JSON.stringify({ code: "validation-failed", title: "Invalid.", errors: { title: ["Give a title."] } }) }]);
    const zelvo = createZelvoClient({ baseUrl: "https://zelvo.example", apiKey: "zvk_x", fetch: fetcher });
    await assert.rejects(zelvo.v1.incidents.post({}), (error: unknown) => {
      assert.ok(error instanceof ZelvoApiError);
      assert.equal(error.status, 400);
      assert.equal(error.code, "validation-failed");
      assert.deepEqual(error.errors.title, ["Give a title."]);
      return true;
    });
  });

  it("sends rate-limited requests again after the wait the API names, and gives up after the limit", async () => {
    const { fetcher, received } = fakeServer([
      { status: 429, body: "{}", headers: { "retry-after": "0" } },
      { status: 429, body: "{}", headers: { "ratelimit-reset": "0" } },
      { status: 201, body: JSON.stringify({ number: "INC-000002" }) },
    ]);
    const zelvo = createZelvoClient({ baseUrl: "https://zelvo.example", apiKey: "zvk_x", fetch: fetcher, maxRetryDelayMs: 5 });
    const created = await zelvo.v1.incidents.post({ title: "Laptop" });
    assert.equal(created?.number, "INC-000002");
    assert.equal(received.length, 3);
    assert.ok(received.every((r) => r.body?.includes('"title":"Laptop"')));

    const busy = fakeServer(Array.from({ length: 4 }, () => ({ status: 429, body: JSON.stringify({ code: "rate-limited" }) })));
    const limited = createZelvoClient({ baseUrl: "https://zelvo.example", apiKey: "zvk_x", fetch: busy.fetcher, maxRetryDelayMs: 1 });
    await assert.rejects(limited.v1.incidents.get(), (e: unknown) => e instanceof ZelvoApiError && e.code === "rate-limited");
    assert.equal(busy.received.length, 4);
  });

  it("exchanges client credentials, keeps the token and refreshes it after a 401", async () => {
    const first = randomUUID();
    const second = randomUUID();
    const { fetcher, received } = fakeServer([
      { status: 200, body: JSON.stringify({ access_token: first, expires_in: 300 }) },
      { status: 200, body: page },
      { status: 200, body: page },
      { status: 401, body: "{}" },
      { status: 200, body: JSON.stringify({ access_token: second, expires_in: 300 }) },
      { status: 200, body: page },
    ]);
    const zelvo = createZelvoClient({
      baseUrl: "https://zelvo.example", fetch: fetcher,
      clientCredentials: { tokenUrl: "https://zelvo.example/auth/realms/zelvo-acme/protocol/openid-connect/token", clientId: "zelvo-int-x", clientSecret: randomBytes(16).toString("hex") },
    });
    await zelvo.v1.incidents.get();
    await zelvo.v1.incidents.get();
    await zelvo.v1.incidents.get();
    assert.match(received[0]!.body ?? "", /grant_type=client_credentials/);
    assert.equal(received[1]!.headers.get("authorization"), `Bearer ${first}`);
    assert.equal(received[2]!.headers.get("authorization"), `Bearer ${first}`);
    assert.equal(received[5]!.headers.get("authorization"), `Bearer ${second}`);
  });

  it("reads ETags and sends them back as If-Match", async () => {
    const { fetcher, received } = fakeServer([
      { status: 200, body: JSON.stringify({ number: "INC-000003" }), headers: { etag: '"42"' } },
      { status: 412, body: JSON.stringify({ code: "version-mismatch" }) },
    ]);
    const zelvo = createZelvoClient({ baseUrl: "https://zelvo.example", apiKey: "zvk_x", fetch: fetcher });
    const id = "0191e9f4-0000-7000-8000-000000000003";
    const etag = new ZelvoETag();
    await zelvo.v1.incidents.byId(id).get(etag.capture());
    assert.equal(etag.value, '"42"');
    await assert.rejects(zelvo.v1.incidents.byId(id).patch({ title: "New" }, etag.ifMatch()), (e: unknown) => e instanceof ZelvoApiError && e.versionMismatch);
    assert.equal(received[1]!.headers.get("if-match"), '"42"');
  });

  it("reads every page", async () => {
    const pages: Record<number, string[]> = { 1: ["a", "b"], 2: ["c", "d"], 3: ["e"] };
    const seen: string[] = [];
    for await (const item of allPages(async (p) => ({ items: pages[p], totalCount: 5 }), 2)) seen.push(item);
    assert.deepEqual(seen, ["a", "b", "c", "d", "e"]);
  });

  it("checks webhook signatures like Standard Webhooks", async () => {
    const key = randomBytes(32);
    const secret = `whsec_${key.toString("base64")}`;
    const id = `msg_${randomUUID()}`;
    const timestamp = String(Math.floor(Date.now() / 1000));
    const body = JSON.stringify({ type: "ticket.created", data: { number: "INC-000001" } });
    const signature = `v1,${createHmac("sha256", key).update(`${id}.${timestamp}.${body}`).digest("base64")}`;
    const other = `v1,${randomBytes(32).toString("base64")}`;
    assert.equal(await verifyWebhook(secret, { id, timestamp, signature }, body), true);
    assert.equal(await verifyWebhook(secret, { id, timestamp, signature: `${other} ${signature}` }, body), true);
    assert.equal(await verifyWebhook(secret, { id, timestamp, signature }, `${body} `), false);
    assert.equal(await verifyWebhook(secret, { id, timestamp, signature: other }, body), false);
    assert.equal(await verifyWebhook(secret, { id, timestamp, signature }, body, { now: Date.now() + 6 * 60_000 }), false);
    assert.equal(await verifyWebhook(secret, webhookHeaders({ "webhook-id": id, "webhook-timestamp": timestamp, "webhook-signature": signature }), body), true);
  });

  it("calls MCP tools and reads JSON or server-sent events", async () => {
    const { fetcher, received } = fakeServer([
      { status: 200, body: JSON.stringify({ jsonrpc: "2.0", id: 1, result: { tools: [{ name: "search_knowledge" }] } }) },
      { status: 200, body: `event: message\ndata: ${JSON.stringify({ jsonrpc: "2.0", id: 2, result: { content: [{ type: "text", text: "ok" }] } })}\n\n`, headers: { "content-type": "text/event-stream" } },
    ]);
    const zelvo = createZelvoClient({ baseUrl: "https://zelvo.example", apiKey: "zvk_x", fetch: fetcher });
    assert.equal((await zelvo.mcp.listTools())[0]!.name, "search_knowledge");
    const result = await zelvo.mcp.callTool("search_knowledge", { query: "printer" });
    assert.equal((result.content as Array<{ text: string }>)[0]!.text, "ok");
    assert.equal(received[1]!.url, "https://zelvo.example/api/v1/mcp");
    assert.equal(parseMcp("not json", "application/json"), null);
  });

  it("works out retry waits and needs credentials", () => {
    assert.equal(retryDelayMs(new Response(null, { headers: { "retry-after": "2" } }), 0, 60_000), 2000);
    assert.equal(retryDelayMs(new Response(null), 2, 60_000), 4000);
    assert.equal(retryDelayMs(new Response(null, { headers: { "retry-after": "120" } }), 0, 1000), 1000);
    assert.throws(() => createZelvoClient({ baseUrl: "https://zelvo.example" }));
  });
});
