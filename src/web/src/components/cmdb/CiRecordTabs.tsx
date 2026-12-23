"use client";

import { useMemo, useState, type ReactNode } from "react";
import { useTranslations } from "next-intl";
import { RecordTabs, type RecordTab } from "@/components/ui";
import type { CiClass, CiRelationshipType } from "@/lib/cmdb";
import type { DigitSystem } from "@/lib/format";
import { CiImpactPanel } from "./CiImpactPanel";
import { CiMap } from "./CiMap";
import { CiRelationships } from "./CiRelationships";

/**
 * The tabs of a configuration item's record page (task U2): Details, Relationships, Impact, the
 * relationship map, Tickets, Discovery (when a source reports the item) and History. The
 * relationships, impact and map reload together when a relationship changes. The map's canvas
 * is drawn while its tab is hidden and fits itself when the tab opens (CiMapCanvas).
 */
export function CiRecordTabs({ itemId, types, classes, canManage, csrfToken, digits, details, tickets, ticketCount, discovery, runbooks, history }: {
  itemId: string;
  types: CiRelationshipType[];
  classes: CiClass[];
  canManage: boolean;
  csrfToken: string;
  digits: DigitSystem;
  details: ReactNode;
  tickets: ReactNode;
  ticketCount: number;
  discovery?: ReactNode;
  /** Task R1: runbooks that may act on the item and their runs. */
  runbooks?: ReactNode;
  history: ReactNode;
}) {
  const t = useTranslations("cmdb");
  const tUi = useTranslations("ui.record");
  const tRunbooks = useTranslations("runbooks");
  const [version, setVersion] = useState(0);
  const tabs = useMemo<RecordTab[]>(() => [
    { key: "details", label: tUi("details"), content: details },
    {
      key: "relationships", label: t("relationships.heading"),
      content: <CiRelationships itemId={itemId} types={types} canManage={canManage} csrfToken={csrfToken} version={version} onChanged={() => setVersion((v) => v + 1)} />,
    },
    { key: "impact", label: t("impact.heading"), content: <CiImpactPanel itemId={itemId} version={version} digits={digits} /> },
    { key: "map", label: t("map.heading"), content: <CiMap itemId={itemId} types={types} classes={classes} version={version} /> },
    { key: "tickets", label: t("tickets.heading"), count: ticketCount, content: tickets },
    ...(discovery ? [{ key: "discovery", label: t("itemDiscovery.heading"), content: discovery }] : []),
    ...(runbooks ? [{ key: "runbooks", label: tRunbooks("title"), content: runbooks }] : []),
    { key: "history", label: tUi("history"), content: history },
  ], [t, tUi, tRunbooks, details, itemId, types, canManage, csrfToken, version, digits, classes, ticketCount, tickets, discovery, runbooks, history]);
  return <RecordTabs label={tUi("tabs")} tabs={tabs} />;
}
