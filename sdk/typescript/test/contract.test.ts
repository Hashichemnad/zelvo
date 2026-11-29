// Task X2: the SDK against a running installation (CI: the test installation). Runs when
// ZELVO_SDK_URL, ZELVO_SDK_API_KEY and ZELVO_SDK_INCIDENT_ID are set (ZELVO_SDK_TENANT optional);
// the key's integration needs incidents.read and incidents.edit.
import { strict as assert } from "node:assert";
import { randomUUID } from "node:crypto";
import { describe, it } from "node:test";
import { allPages, createZelvoClient, ZelvoApiError, ZelvoETag } from "../src/index.js";

const { ZELVO_SDK_URL: url, ZELVO_SDK_API_KEY: apiKey, ZELVO_SDK_INCIDENT_ID: incident, ZELVO_SDK_TENANT: tenant } = process.env;

describe("Zelvo SDK (TypeScript) against an installation", { skip: !url || !apiKey || !incident ? "set ZELVO_SDK_URL, ZELVO_SDK_API_KEY and ZELVO_SDK_INCIDENT_ID" : false }, () => {
  it("reads, changes and lists incidents, and refusals are typed", async () => {
    const zelvo = createZelvoClient({ baseUrl: url!, apiKey: apiKey!, tenant });
    assert.equal((await zelvo.v1.system.info.get())?.product, "Zelvo");
    const etag = new ZelvoETag();
    const read = await zelvo.v1.incidents.byId(incident!).get(etag.capture());
    assert.match(read?.number ?? "", /^INC-/);
    assert.ok(etag.value);
    await zelvo.v1.incidents.byId(incident!).patch({ title: `SDK contract test (TypeScript) ${new Date().toISOString()}` }, etag.ifMatch());
    await assert.rejects(zelvo.v1.incidents.byId(incident!).patch({ title: "Stale" }, etag.ifMatch()),
      (e: unknown) => e instanceof ZelvoApiError && e.status === 412 && e.code === "version-mismatch");
    await assert.rejects(zelvo.v1.incidents.byId(randomUUID()).get(), (e: unknown) => e instanceof ZelvoApiError && e.status === 404);
    await assert.rejects(zelvo.v1.incidents.post({ title: "Not for integrations" }), (e: unknown) => e instanceof ZelvoApiError && e.code === "people-only");
    let seen = 0;
    for await (const _ of allPages((page, pageSize) => zelvo.v1.incidents.get({ queryParameters: { page, pageSize } }), 1)) seen++;
    assert.ok(seen >= 1);
  });
});
