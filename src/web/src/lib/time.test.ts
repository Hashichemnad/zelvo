import { filterQuery, readFilter } from "./reports";
import { contractMonths, formatDuration, formatElapsed, lastMonth, readDuration, recentMonths, ticketHref, todayIn, workTypeKey } from "./time";

const t = (key: string, values: Record<string, string>) => `${key}:${Object.values(values).join(",")}`;

describe("time (task T3)", () => {
  it("writes durations in hours and minutes and the reader's digits", () => {
    expect(formatDuration(45, t, "en", "latn")).toBe("minutes:45");
    expect(formatDuration(120, t, "en", "latn")).toBe("hours:2");
    expect(formatDuration(95, t, "ar", "arab")).toBe("hoursMinutes:١,٣٥");
    expect(formatElapsed(3725.9, "en", "latn")).toBe("1:02:05");
    expect(formatElapsed(-3, "en", "latn")).toBe("0:00:00");
  });

  it("reads one minute to a day, in whole numbers", () => {
    expect(readDuration("1", "30")).toBe(90);
    expect(readDuration("", "5")).toBe(5);
    expect(readDuration("24", "")).toBe(1440);
    for (const [h, m] of [["", ""], ["0", "0"], ["24", "1"], ["1.5", "0"], ["-1", "90"], ["x", "1"]] as const) expect(readDuration(h, m)).toBeNull();
  });

  it("knows the organisation's day and its months", () => {
    expect(todayIn("Asia/Dubai", new Date("2026-12-31T21:00:00Z"))).toBe("2027-01-01");
    expect(recentMonths("2026-02-10", 3)).toEqual(["2026-02", "2026-01", "2025-12"]);
    expect(lastMonth("2027-01-01")).toBe("2026-12");
    const months = contractMonths("2026-12-23");
    expect([months[0], months[12], months.at(-1)]).toEqual(["2027-12", "2026-12", "2024-12"]);
  });

  it("makes keys for new kinds of work and links to the staff page of each record type", () => {
    expect(workTypeKey("On-site visit!", ["on-site-visit"])).toBe("on-site-visit-2");
    expect(workTypeKey("زيارة", [])).toBe("kind");
    expect(ticketHref({ id: "1", type: "Custom", recordType: "facilities" })).toBe("/records/facilities/1");
    expect(ticketHref({ id: "1", type: "Complaint", recordType: null })).toBe("/customer-voice/1");
  });

  it("keeps a report's client, and only a real one", () => {
    const id = "0190aaaa-0000-7000-8000-000000000001";
    expect(filterQuery(readFilter({ client: id }))).toBe(`client=${id}`);
    expect(filterQuery(readFilter({ client: "all" }))).toBe("client=all");
    expect(filterQuery(readFilter({ client: "x' or 1=1" }))).toBe("");
  });
});
