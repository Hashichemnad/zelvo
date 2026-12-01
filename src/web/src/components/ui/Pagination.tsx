import { ChevronLeft, ChevronRight } from "lucide-react";
import { useTranslations } from "next-intl";
import { Link } from "@/i18n/navigation";
import { buttonClass } from "./Button";

/**
 * Previous and next page links of a server-paged list (task U2), keeping its filters and sort.
 * The arrows follow the reading direction (flipped in Arabic).
 */
export function Pagination({ page, pageSize, totalCount, href }: { page: number; pageSize: number; totalCount: number; href: (page: number) => string }) {
  const t = useTranslations("ui.pagination");
  const pages = Math.max(1, Math.ceil(totalCount / pageSize));
  if (pages <= 1) return null;
  return (
    <nav aria-label={t("label")} className="flex items-center gap-3" data-testid="pagination">
      {page > 1 && (
        <Link href={href(page - 1)} className={buttonClass("secondary", "sm")} rel="prev">
          <ChevronLeft aria-hidden="true" className="size-4 rtl:rotate-180" />
          {t("previous")}
        </Link>
      )}
      <span className="text-sm text-ink-muted">{t("page", { page, pages })}</span>
      {page < pages && (
        <Link href={href(page + 1)} className={buttonClass("secondary", "sm")} rel="next">
          {t("next")}
          <ChevronRight aria-hidden="true" className="size-4 rtl:rotate-180" />
        </Link>
      )}
    </nav>
  );
}
