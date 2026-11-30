import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { NextIntlClientProvider } from "next-intl";
import ar from "../../../messages/ar.json";
import en from "../../../messages/en.json";
import { checkAnswers } from "@/lib/forms/check";
import type { FormField, ResolvedField } from "@/lib/forms/types";
import { isAverage, maxTarget, type MySurveyForm } from "@/lib/surveys";
import { ExperienceTargetsEditor, SurveyAnswerForm } from "./Surveys";

const push = vi.fn();
const refresh = vi.fn();
vi.mock("@/i18n/navigation", () => ({
  useRouter: () => ({ push, refresh }),
  Link: ({ href, children, ...rest }: { href: string; children: React.ReactNode }) => <a href={href} {...rest}>{children}</a>,
}));

afterEach(() => {
  vi.unstubAllGlobals();
  push.mockReset();
  refresh.mockReset();
});

function withIntl(node: React.ReactNode, locale: "en" | "ar" = "en") {
  return render(
    <NextIntlClientProvider locale={locale} messages={locale === "ar" ? ar : en} timeZone="Asia/Dubai">
      {node}
    </NextIntlClientProvider>,
  );
}

const ok = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { "content-type": "application/json" } });

const fields: ResolvedField[] = [
  { field: { key: "score", type: "Score", required: true, label: { en: "How likely are you to recommend us?", ar: "ما مدى احتمال أن توصوا بنا؟" } }, fieldSetId: null },
  { field: { key: "effort", type: "Effort", label: { en: "How hard was it?", ar: "ما مدى الصعوبة؟" } }, fieldSetId: null },
];

function survey(): MySurveyForm {
  return {
    invitationId: "inv-1", name: { en: "How did we do?", ar: "كيف كانت خدمتنا؟" }, intro: { en: null, ar: null }, anonymous: false,
    ticketNumber: "INC-000001", ticketTitle: "Laptop", expiresAt: new Date().toISOString(),
    form: { form: { id: "f", key: "survey", versionId: "v1", versionNumber: 1 }, fields, defaults: {}, references: {} },
  };
}

describe("answering a survey", () => {
  it("offers the 0–10 scale as radio buttons and sends the chosen numbers with the form version", async () => {
    const fetchMock = vi.fn().mockResolvedValue(ok({ answered: true, followUpNumber: null }));
    vi.stubGlobal("fetch", fetchMock);
    withIntl(<SurveyAnswerForm survey={survey()} csrfToken="csrf" />);

    const scale = screen.getByRole("group", { name: /How likely are you to recommend us/ });
    expect(scale.querySelectorAll("input[type=radio]")).toHaveLength(11);
    expect(screen.getByText("0: not at all likely")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("radio", { name: "8" }));
    fireEvent.click(screen.getAllByRole("radio", { name: "2" })[1]!);
    fireEvent.click(screen.getByRole("button", { name: "Send my answers" }));

    expect(await screen.findByText("Thank you. Your answers were sent.")).toBeInTheDocument();
    const [url, init] = fetchMock.mock.calls[0]!;
    expect(url).toContain("/v1/me/surveys/inv-1");
    expect(JSON.parse((init as RequestInit).body as string)).toEqual({ formVersionId: "v1", answers: { score: 8, effort: 2 } });
  });

  it("shows the server's problems under the question, in Arabic", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(ok({ code: "form-answers-invalid", formErrors: [{ field: "score", code: "scale" }] }, 400)));
    withIntl(<SurveyAnswerForm survey={survey()} csrfToken="csrf" />, "ar");
    fireEvent.click(screen.getAllByRole("radio", { name: "5" })[0]!);
    fireEvent.click(screen.getByRole("button", { name: "إرسال الإجابات" }));
    expect(await screen.findByText("يُرجى اختيار أحد الأرقام.")).toBeInTheDocument();
  });

  it("asks for the required score before sending anything", async () => {
    const fetchMock = vi.fn();
    vi.stubGlobal("fetch", fetchMock);
    withIntl(<SurveyAnswerForm survey={survey()} csrfToken="csrf" />);
    fireEvent.click(screen.getByRole("button", { name: "Send my answers" }));
    expect(await screen.findByText(en.forms.renderer.errors.required)).toBeInTheDocument();
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("checks scales in the browser like the server does", () => {
    const plain = fields.map((f) => f.field as FormField);
    expect(checkAnswers(plain, { score: 11 }, {}).errors.some((e) => e.code === "scale")).toBe(true);
    expect(checkAnswers(plain, { score: 10, effort: 1 }, {}).errors).toEqual([]);
    expect(checkAnswers(plain, {}, {}).errors).toEqual([{ field: "score", code: "required" }]);
  });
});

describe("experience targets", () => {
  it("asks for a survey for score targets and sends the target", async () => {
    const fetchMock = vi.fn().mockResolvedValue(ok({ id: "x" }, 201));
    vi.stubGlobal("fetch", fetchMock);
    withIntl(<ExperienceTargetsEditor targets={[]} surveys={[{ id: "s1", name: { en: "How did we do?", ar: null } }]} csrfToken="csrf" />);
    fireEvent.change(screen.getByRole("combobox", { name: "What it measures" }), { target: { value: "SurveyScore" } });
    expect(screen.getByRole("combobox", { name: "Survey" })).toHaveValue("s1");
    const name = screen.getByRole("group", { name: "Name" });
    fireEvent.change(name.querySelector("input[lang=en]")!, { target: { value: "Score of 8" } });
    fireEvent.change(screen.getByRole("spinbutton", { name: "Target (at least)" }), { target: { value: "8" } });
    fireEvent.click(screen.getByRole("button", { name: "Add" }));
    await waitFor(() => expect(refresh).toHaveBeenCalled());
    expect(JSON.parse((fetchMock.mock.calls[0]![1] as RequestInit).body as string)).toEqual({
      name: { en: "Score of 8", ar: null }, metric: "SurveyScore", surveyId: "s1", target: 8, period: "Month",
    });
    expect([isAverage("Effort"), isAverage("Happiness"), maxTarget("SurveyScore")]).toEqual([true, false, 10]);
  });
});
