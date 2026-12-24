import { ClientChip } from "@/components/clients/ClientChip";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { JoinWithCode } from "@/components/cobrowse/JoinWithCode";
import { Badge, DataTable, EmptyState, PageHeader, SectionCard, SegmentNav, type Column } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import type { CobrowseSession } from "@/lib/cobrowse";
import { getDisplayFormat } from "@/lib/display";
import { formatDateTime } from "@/lib/format";
import { requireSignedIn } from "@/lib/signed-in";

export async function generateMetadata({ params }: PageProps<"/[locale]/cobrowse">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "cobrowse.list" });
  return { title: t("title") };
}

/**
 * Co-browse sessions (module 31, task S2): the agent's own, or every session for team leads
 * (`cobrowse.review`), with who, which ticket or chat, how it ended and the agent's note; and
 * "Join with a code" for requesters who started "Get help". Nothing of the page itself is kept.
 */
export default async function CobrowsePage({ params, searchParams }: PageProps<"/[locale]/cobrowse">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/cobrowse`);
  const t = await getTranslations({ locale, namespace: "cobrowse.list" });
  const tState = await getTranslations({ locale, namespace: "cobrowse.viewer" });
  if (!user?.permissions.includes("cobrowse.use")) {
    return <p role="alert">{t(user ? "noAccess" : "unavailable")}</p>;
  }
  const open = (await searchParams).show !== "all";
  const [sessions, format] = await Promise.all([
    getJsonAs<CobrowseSession[]>(`/api/v1/cobrowse/sessions${open ? "?open=true" : ""}`, session.data.accessToken, tenant),
    getDisplayFormat(),
  ]);
  const display = { locale, ...format };
  const when = (value: string | null) => (value ? formatDateTime(new Date(value), display) : "—");
  const review = user.permissions.includes("cobrowse.review");
  const columns: Column<CobrowseSession>[] = [
    { key: "requester", header: t("requester"), cell: (s) => <span className="inline-flex flex-col items-start gap-1"><Link href={`/cobrowse/${s.id}`} className="font-semibold text-brand underline-offset-4 hover:underline"><bdi>{s.requesterName}</bdi></Link>{s.ticketId ? <ClientChip kind="ticket" id={s.ticketId} /> : s.chatSessionId && <ClientChip kind="chat" id={s.chatSessionId} />}</span> },
    ...(review ? [{ key: "agent", header: t("agent"), cell: (s: CobrowseSession) => <bdi>{s.agentName ?? "—"}</bdi> }] : []),
    { key: "from", header: t("from"), cell: (s) => s.ticketNumber ? <span className="whitespace-nowrap font-mono" dir="ltr">{s.ticketNumber}</span> : s.chatSessionId ? t("fromChat") : t("fromCode") },
    { key: "state", header: t("state"), cell: (s) => <Badge tone={s.state === "Active" ? "ok" : s.state === "Ended" ? "neutral" : "brand"}>{tState(`state.${s.state}`)}</Badge> },
    { key: "started", header: t("started"), cell: (s) => when(s.acceptedAt ?? s.createdAt) },
    { key: "ended", header: t("ended"), cell: (s) => s.endedAt ? `${when(s.endedAt)} · ${tState(`endReason.${s.endReason ?? "Agent"}`)}` : "—" },
    { key: "note", header: t("note"), cell: (s) => <span dir="auto" className="line-clamp-2">{s.agentNote ?? "—"}</span> },
  ];
  return (
    <div className="space-y-6">
      <PageHeader title={t("title")} description={review ? t("descriptionLead") : t("description")} />
      <SectionCard title={t("joinTitle")}>
        <JoinWithCode csrfToken={session.data.csrfToken} />
      </SectionCard>
      <SegmentNav
        label={t("show")}
        items={[
          { key: "open", label: t("open"), href: "/cobrowse", current: open },
          { key: "all", label: t("all"), href: "/cobrowse?show=all", current: !open },
        ]}
      />
      {!sessions ? (
        <p role="alert">{t("unavailable")}</p>
      ) : sessions.length === 0 ? (
        <EmptyState title={open ? t("emptyOpen") : t("empty")} />
      ) : (
        <div data-testid="cobrowse-table">
          <DataTable id="cobrowse" caption={t("title")} captionHidden columns={columns} rows={sessions} rowKey={(s) => s.id} />
        </div>
      )}
    </div>
  );
}
