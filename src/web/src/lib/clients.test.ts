import { describe, expect, it } from "vitest";
import { isClientChoice, withClient } from "./clients";

const alpha = "0190aaaa-0000-7000-8000-000000000001";
const beta = "0190aaaa-0000-7000-8000-000000000002";

describe("withClient", () => {
  it("narrows lists and marks new records", () => {
    expect(withClient("/api/v1/incidents?page=2", "GET", alpha)).toBe(`/api/v1/incidents?page=2&client=${alpha}`);
    expect(withClient("/api/v1/problems", "POST", "own")).toBe("/api/v1/problems?client=own");
  });

  it("leaves records opened by their address, changes and the person's own things alone", () => {
    expect(withClient(`/api/v1/incidents/${beta}`, "GET", alpha)).toBe(`/api/v1/incidents/${beta}`);
    expect(withClient("/api/v1/incidents", "PUT", alpha)).toBe("/api/v1/incidents");
    for (const path of ["/api/v1/me", "/api/v1/me/tickets?open=true", "/api/v1/clients", "/api/v1/settings/incidents", "/api/v1/portal/search?q=x"]) {
      expect(withClient(path, "GET", alpha)).toBe(path);
    }
  });

  it("lets a list's own filter win, also to show every client", () => {
    expect(withClient(`/api/v1/incidents?client=${beta}`, "GET", alpha)).toBe(`/api/v1/incidents?client=${beta}`);
    expect(withClient("/api/v1/incidents?client=all&page=2", "GET", alpha)).toBe("/api/v1/incidents?page=2");
    expect(withClient("/api/v1/incidents?client=all", "GET", null)).toBe("/api/v1/incidents");
  });

  it("ignores a cookie that is neither a client nor the organisation", () => {
    expect(isClientChoice("x&role=admin")).toBe(false);
    expect(withClient("/api/v1/incidents", "GET", "x&role=admin")).toBe("/api/v1/incidents");
    expect(withClient("/api/v1/incidents", "GET", undefined)).toBe("/api/v1/incidents");
  });
});
