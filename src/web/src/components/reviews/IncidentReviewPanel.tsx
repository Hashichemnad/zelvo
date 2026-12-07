import { getTranslations } from "next-intl/server";
import { StartReviewButton } from "@/components/reviews/Reviews";
import { Link } from "@/i18n/navigation";
import type { IncidentReviewState } from "@/lib/reviews";

/**
 * The incident's post-incident review (task P1) on the staff incident page: a link to it with its
 * status, or "Start the review" for incident managers once a major incident or P1 is resolved,
 * and whether the tenant requires reviews (Zelvo then starts it).
 */
export async function IncidentReviewPanel({ incidentId, state, csrfToken }: { incidentId: string; state: IncidentReviewState | null; csrfToken: string }) {
  if (!state || (!state.review && !state.canStart && !state.required)) return null;
  const t = await getTranslations("reviews");
  return (
    <section aria-labelledby="incident-review-heading" className="space-y-2 rounded-card border border-line p-(--space-card) bg-surface shadow-card" data-testid="incident-review">
      <h2 id="incident-review-heading" className="text-xl font-bold">{t("panelHeading")}</h2>
      {state.review ? (
        <p>
          <Link href={`/reviews/${state.review.id}`} className="font-mono font-semibold text-brand underline-offset-4 hover:underline whitespace-nowrap" dir="ltr">{state.review.number}</Link>
          {" · "}{t(`statuses.${state.review.status}`)}
        </p>
      ) : state.canStart ? (
        <>
          <p>{t(state.required ? "requiredSoon" : "offered")}</p>
          <StartReviewButton incidentId={incidentId} csrfToken={csrfToken} />
        </>
      ) : <p>{t("requiredLater")}</p>}
    </section>
  );
}
