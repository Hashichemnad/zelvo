"use client";

import { useEffect, useState, type ReactNode } from "react";
import { Tabs } from "./Tabs";

export interface RecordTab {
  key: string;
  label: ReactNode;
  /** A number after the label (comments, related items). */
  count?: number;
  content: ReactNode;
}

const prefix = "#tab-";

/**
 * The tabs of a record page (task U2): Conversation, Details, Related and History (as the record
 * has them). The open tab is kept in the address's fragment (`#tab-history`), so a link or a
 * reload opens the same tab, and moving between tabs never reloads the page. Every tab's content
 * stays in the page (hidden while another is open), so forms keep what was typed.
 */
export function RecordTabs({ label, tabs, revealOn = {} }: {
  label: string;
  tabs: RecordTab[];
  /**
   * Window events that open a tab: `{ "zelvo:compose": "conversation" }` shows the conversation
   * when a keyboard shortcut or "Insert into reply" starts a reply.
   */
  revealOn?: Record<string, string>;
}) {
  const [value, setValue] = useState(tabs[0]?.key ?? "");
  const reveal = JSON.stringify(revealOn);

  useEffect(() => {
    const map = JSON.parse(reveal) as Record<string, string>;
    const handlers = Object.entries(map).map(([event, key]) => {
      const handler = () => setValue(key);
      window.addEventListener(event, handler);
      return [event, handler] as const;
    });
    return () => handlers.forEach(([event, handler]) => window.removeEventListener(event, handler));
  }, [reveal]);

  useEffect(() => {
    const fromHash = () => {
      const key = window.location.hash.startsWith(prefix) ? window.location.hash.slice(prefix.length) : "";
      if (tabs.some((t) => t.key === key)) setValue(key);
    };
    fromHash();
    window.addEventListener("hashchange", fromHash);
    return () => window.removeEventListener("hashchange", fromHash);
  }, [tabs]);

  const change = (key: string) => {
    setValue(key);
    try {
      window.history.replaceState(window.history.state, "", `${window.location.pathname}${window.location.search}${prefix}${key}`);
    } catch {
      // No history (tests): the tab still changes.
    }
  };

  return (
    <div className="rounded-card border border-line bg-surface px-(--space-card) pb-(--space-card) pt-2 text-ink shadow-card" data-testid="record-tabs">
      <Tabs
        label={label}
        value={value}
        onChange={change}
        items={tabs.map((t) => ({
          key: t.key,
          label: (
            <span className="inline-flex items-center gap-1.5" data-testid={`tab-${t.key}`}>
              {t.label}
              {t.count !== undefined && t.count > 0 && <span className="rounded-pill bg-surface-muted px-1.5 text-xs text-ink-muted">{t.count}</span>}
            </span>
          ),
          content: <div className="space-y-(--space-gap)">{t.content}</div>,
        }))}
      />
    </div>
  );
}
