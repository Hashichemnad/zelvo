import { getTranslations, setRequestLocale } from "next-intl/server";
import { VirtualAgentActionsPanel } from "@/components/settings/ai/VirtualAgentActionsPanel";
import { getJsonAs } from "@/lib/api";
import { requireSignedIn } from "@/lib/signed-in";
import type { VirtualAgentAction, VirtualAgentActionChoices } from "@/lib/virtual-agent";

export async function generateMetadata({ params }: PageProps<"/[locale]/settings/ai/virtual-agent-actions">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "settings.ai.tabs" });
  return { title: t("virtualAgentActions") };
}

/** Settings → AI → Virtual agent actions (task V2): what the virtual agent may do for people. */
export default async function VirtualAgentActionsPage({ params }: PageProps<"/[locale]/settings/ai/virtual-agent-actions">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/settings/ai/virtual-agent-actions`);
  if (!user?.permissions.includes("ai.manage")) {
    return null;
  }
  const [actions, choices, t] = await Promise.all([
    getJsonAs<VirtualAgentAction[]>("/api/v1/ai/virtual-agent/actions", session.data.accessToken, tenant),
    getJsonAs<VirtualAgentActionChoices>("/api/v1/ai/virtual-agent/actions/choices", session.data.accessToken, tenant),
    getTranslations({ locale, namespace: "settings" }),
  ]);
  if (!actions || !choices) {
    // Module 23 is not in the license, or the API is not reachable.
    return <p role="alert">{t("unavailable")}</p>;
  }
  return <VirtualAgentActionsPanel initial={actions} choices={choices} csrfToken={session.data.csrfToken} locale={locale} />;
}
