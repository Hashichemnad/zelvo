import { getTranslations, setRequestLocale } from "next-intl/server";
import { NewImprovementItemForm } from "@/components/improvement/Improvement";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import type { GroupSummary } from "@/lib/directory";
import type { VoiceThemeDetail } from "@/lib/improvement";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/improvement/new">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "improvement.register" });
  return { title: t("newTitle") };
}

/** A new item of the continual improvement register (task P2, improvement.manage), optionally from a theme (?themeId=). */
export default async function NewImprovementItemPage({ params, searchParams }: PageProps<"/[locale]/improvement/new">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/improvement/new`);
  const t = await getTranslations({ locale, namespace: "improvement.register" });
  const permissions = user?.permissions ?? [];
  if (!permissions.includes("improvement.manage")) {
    return (
      <section className="space-y-4">
        <h1 className="text-3xl font-bold text-brand">{t("newTitle")}</h1>
        <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>
      </section>
    );
  }
  const raw = await searchParams;
  const themeId = typeof raw.themeId === "string" && /^[0-9a-f-]{36}$/i.test(raw.themeId) ? raw.themeId : null;
  const token = session.data.accessToken;
  const [detail, groups] = await Promise.all([
    themeId ? getJsonAs<VoiceThemeDetail>(`/api/v1/voice-themes/${themeId}`, token, tenant) : Promise.resolve(null),
    permissions.includes("directory.read") ? getJsonAs<GroupSummary[]>("/api/v1/groups", token, tenant) : Promise.resolve(null),
  ]);
  return (
    <section aria-labelledby="new-item-heading" className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <h1 id="new-item-heading" className="text-3xl font-bold text-brand">{t("newTitle")}</h1>
        <Link href="/improvement" className="px-2 py-2 font-semibold text-brand underline-offset-4 hover:underline">{t("back")}</Link>
      </div>
      <NewImprovementItemForm csrfToken={session.data.csrfToken} theme={detail ? { id: detail.theme.id, title: detail.theme.title } : null}
        groups={(groups ?? []).filter((g) => g.active).map((g) => ({ id: g.id, name: g.name }))} />
    </section>
  );
}
