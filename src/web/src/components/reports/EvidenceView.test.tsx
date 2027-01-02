import { render, screen, within } from "@testing-library/react";
import { createTranslator, NextIntlClientProvider } from "next-intl";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import type { EvidenceReport } from "@/lib/evidence";
import { EvidenceView } from "./EvidenceView";

vi.mock("next-intl/server", () => ({
  getTranslations: async ({ locale, namespace }: { locale: "en" | "ar"; namespace: "reports" }) => createTranslator({ locale, messages: locale === "en" ? en : ar, namespace }),
}));
vi.mock("@/i18n/navigation", () => ({
  Link: ({ href, children, ...rest }: { href: string; children: React.ReactNode }) => <a href={href} {...rest}>{children}</a>,
  useRouter: () => ({ refresh: vi.fn() }),
}));

const report: EvidenceReport = {
  from: "2026-10-01",
  to: "2026-12-31",
  sections: [
    {
      key: "changes", clauses: ["8.5.1"],
      figures: [{ key: "created", value: 12, unit: "Count" }, { key: "responseMet", value: null, unit: "Percent" }],
      samples: [{
        kind: "Change", number: "CHG-000004", title: { en: "Replace the disk", ar: "استبدال القرص" }, state: "Closed", at: "2026-11-02T08:00:00Z", path: "changes/c1", people: null,
        approvals: [{ action: "approved", by: "Omar Lead", at: "2026-11-01T08:00:00Z", note: "Low risk" }],
      }],
    },
    { key: "incidents", clauses: ["8.6.1", "7.4"], figures: [{ key: "created", value: 1400, unit: "Count" }], samples: null },
    { key: "audit", clauses: ["9.2"], figures: [], samples: [] },
  ],
  audit: { valid: true, eventsChecked: 5120, firstInvalidSequence: null, verifiedAt: "2027-01-02T08:00:00Z", verifiedBy: "Aisha Auditor" },
};

async function show(locale: "en" | "ar", value: EvidenceReport, canVerify = true) {
  const view = await EvidenceView({ report: value, canVerify, display: { locale, calendar: "gregory", digits: locale === "ar" ? "arab" : "latn", timeZone: "Asia/Dubai" } });
  return render(<NextIntlClientProvider locale={locale} messages={locale === "en" ? en : ar}>{view}</NextIntlClientProvider>);
}

describe("EvidenceView (task Q2)", () => {
  it("shows each section's clauses, figures, samples and who approved them", async () => {
    await show("en", report);
    const changes = screen.getByRole("region", { name: en.reports.evidence.sections.changes });
    expect(changes).toHaveTextContent("8.5.1");
    expect(within(changes).getByText("12")).toBeInTheDocument();
    expect(within(changes).getByText(en.reports.labels.noData)).toBeInTheDocument();
    expect(within(changes).getByRole("link", { name: "CHG-000004 Replace the disk" })).toHaveAttribute("href", "/changes/c1");
    expect(changes).toHaveTextContent("Omar Lead");
    expect(changes).toHaveTextContent("Low risk");
    expect(screen.getByTestId("evidence-section-incidents")).toHaveTextContent(en.reports.evidence.samplesHidden);
    expect(screen.getByTestId("evidence-audit")).toHaveAttribute("data-state", "valid");
    expect(screen.getByTestId("evidence-audit")).toHaveTextContent("5,120");
    expect(screen.getByTestId("evidence-audit")).toHaveTextContent("Aisha Auditor");
  });

  it("warns when the audit log was changed, and hides the button from people who cannot verify it, in Arabic", async () => {
    await show("ar", { ...report, audit: { ...report.audit!, valid: false, firstInvalidSequence: 7 } }, false);
    expect(screen.getByRole("alert")).toHaveTextContent("القيد ٧");
    expect(screen.queryByTestId("verify-audit")).toBeNull();
    expect(screen.getByRole("link", { name: "CHG-000004 استبدال القرص" })).toBeInTheDocument();
  });

  it("keeps an approver's name and the date apart, so a Latin name does not break an Arabic date", async () => {
    await show("ar", report);
    const name = within(screen.getByTestId("evidence-section-changes")).getByText("Omar Lead");
    expect(name.tagName).toBe("BDI");
    expect(name.nextElementSibling?.tagName).toBe("BDI");
    expect(name.nextElementSibling).toHaveTextContent("نوفمبر");
  });

  it("says when the audit log was never verified", async () => {
    await show("en", { ...report, audit: null });
    expect(screen.getByTestId("evidence-audit")).toHaveTextContent(en.reports.evidence.auditNever);
  });
});
