import { beforeEach, describe, expect, it, vi } from "vitest";
import { clientOfSession, forgetPersonClients } from "./person-client";

describe("the client of a signed-in person (task T2)", () => {
  beforeEach(forgetPersonClients);

  it("is asked once for the many links a page fetches ahead of time, and again after a minute", async () => {
    const lookup = vi.fn(async () => "clinic");
    const now = 1_000_000;
    expect(await Promise.all(Array.from({ length: 20 }, () => clientOfSession("a", lookup, now)))).toEqual(Array(20).fill("clinic"));
    await clientOfSession("a", lookup, now + 59_000);
    expect(lookup).toHaveBeenCalledTimes(1);
    await clientOfSession("a", lookup, now + 61_000);
    expect(lookup).toHaveBeenCalledTimes(2);
  });

  it("is kept for people without a client too, and never shared between sessions", async () => {
    const none = vi.fn(async () => null);
    expect(await clientOfSession("a", none)).toBeNull();
    expect(await clientOfSession("a", none)).toBeNull();
    expect(none).toHaveBeenCalledTimes(1);
    expect(await clientOfSession("b", async () => "logistics")).toBe("logistics");
  });

  it("is asked again when the API could not say", async () => {
    expect(await clientOfSession("a", async () => undefined)).toBeNull();
    expect(await clientOfSession("a", async () => { throw new Error("unreachable"); })).toBeNull();
    expect(await clientOfSession("a", async () => "clinic")).toBe("clinic");
  });
});
