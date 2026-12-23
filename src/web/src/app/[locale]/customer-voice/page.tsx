import { getTranslations, setRequestLocale } from "next-intl/server";
import { StaffVoiceTable, voiceSorts } from "@/components/voice/StaffVoiceTable";
import { EmptyState, FilterPanel, FilterSelect, PageHeader, Pagination, buttonClass } from "@/components/ui";
import { Link } from "@/i18n/navigation";
import { getJsonAs } from "@/lib/api";
import { getDisplayFormat } from "@/lib/display";
import { ticketStates } from "@/lib/incidents";
import { listHref, pick, readListQuery, type ListQuery } from "@/lib/list-query";
import { requireSignedIn } from "@/lib/signed-in";
import { voiceTypes, type VoicePage } from "@/lib/voice";

export async function generateMetadata({ params }: PageProps<"/[locale]/customer-voice">) {
  const { locale } = await params;
  const t = await getTranslations({ locale, namespace: "voice.staff" });
  return { title: t("title") };
}

/** Complaints, inquiries and suggestions for staff (voice.read): filter by type, open, state, assignee and group; sorted by the API (task U2: on the list pattern). */
export default async function CustomerVoicePage({ params, searchParams }: PageProps<"/[locale]/customer-voice">) {
  const { locale } = await params;
  setRequestLocale(locale);
  const { session, tenant, user } = await requireSignedIn(locale, `/${locale}/customer-voice`);
  const t = await getTranslations({ locale, namespace: "voice.staff" });
  const tVoice = await getTranslations({ locale, namespace: "voice" });
  const tStates = await getTranslations({ locale, namespace: "incidents.states" });
  if (!user?.permissions.includes("voice.read")) {
    return <p role="alert">{user ? t("noAccess") : t("unavailable")}</p>;
  }
  const raw = readListQuery(await searchParams, ["type", "state", "open", "assignee", "group", "sort", "page"]);
  const allowed = (key: string, values: readonly string[]) => (raw[key] && values.includes(raw[key]) ? raw[key] : "");
  const type = allowed("type", voiceTypes);
  const state = allowed("state", ticketStates);
  const assignee = allowed("assignee", ["me", "none"]);
  const group = allowed("group", ["mine", "none"]);
  const open = raw.open === "false" ? "false" : "true";
  const sort = allowed("sort", voiceSorts);
  const requested = Number(raw.page);
  const page = Number.isInteger(requested) && requested > 0 && requested < 10_000 ? requested : 1;
  const client: ListQuery = raw.client ? { client: raw.client } : {};
  const filter: ListQuery = { ...client, ...(type ? { type } : {}), ...(state ? { state } : { open }), ...(assignee ? { assignee } : {}), ...(group ? { group } : {}) };
  // The page's address: the filters as chosen (open only when "all" was chosen), the sort and the page.
  const query: ListQuery = {
    ...client, ...(type ? { type } : {}), ...(state ? { state } : {}), ...(open === "false" ? { open } : {}), ...(assignee ? { assignee } : {}), ...(group ? { group } : {}),
    ...(sort ? { sort } : {}), ...(page > 1 ? { page: String(page) } : {}),
  };
  const [records, format] = await Promise.all([
    getJsonAs<VoicePage>(`/api/v1/customer-voice?${new URLSearchParams({ ...filter, ...(sort ? { sort } : {}), page: String(page), pageSize: "25" })}`, session.data.accessToken, tenant),
    getDisplayFormat(),
  ]);
  const sortOnly = pick(query, ["sort"]);
  const active = [type, state, assignee, group].filter(Boolean).length + (open === "false" ? 1 : 0) + (raw.client ? 1 : 0);
  return (
    <section aria-labelledby="voice-heading" className="space-y-(--space-gap)">
      <PageHeader
        title={<span id="voice-heading">{t("title")}</span>}
        description={t("list.intro")}
        actions={user.permissions.includes("voice.report") ? <Link href="/customer-voice/report" className={buttonClass("secondary")}>{t("report")}</Link> : undefined}
      />
      <FilterPanel label={t("filters")} active={active} clearHref={listHref("/customer-voice", sortOnly, {})} keep={sortOnly}>
        <FilterSelect label={tVoice("fields.type")} name="type" value={type}>
          <option value="">{t("anyType")}</option>
          {voiceTypes.map((v) => <option key={v} value={v}>{tVoice(`types.${v}`)}</option>)}
        </FilterSelect>
        <FilterSelect label={tVoice("fields.state")} name="state" value={state}>
          <option value="">{t("anyState")}</option>
          {ticketStates.map((s) => <option key={s} value={s}>{tStates(s)}</option>)}
        </FilterSelect>
        <FilterSelect label={t("openFilter")} name="open" value={open}>
          <option value="true">{t("openOnly")}</option>
          <option value="false">{t("all")}</option>
        </FilterSelect>
        <FilterSelect label={tVoice("fields.assignee")} name="assignee" value={assignee}>
          <option value="">{t("anyone")}</option>
          <option value="me">{t("me")}</option>
          <option value="none">{tVoice("nobody")}</option>
        </FilterSelect>
        <FilterSelect label={t("group")} name="group" value={group}>
          <option value="">{t("anyGroup")}</option>
          <option value="mine">{t("myGroups")}</option>
          <option value="none">{t("noGroup")}</option>
        </FilterSelect>
      </FilterPanel>
      {!records ? <p role="alert">{t("unavailable")}</p> : records.items.length === 0 ? <EmptyState title={t("empty")} /> : (
        <>
          <p className="text-sm text-ink-muted" aria-live="polite">{t("list.count", { count: records.totalCount })}</p>
          <StaffVoiceTable records={records.items} display={{ locale, ...format }} query={query} />
          <Pagination page={records.page} pageSize={records.pageSize} totalCount={records.totalCount} href={(n) => listHref("/customer-voice", query, { page: String(n) })} />
        </>
      )}
    </section>
  );
}
