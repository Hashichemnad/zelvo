import { useTranslations } from "next-intl";
import { segmentLinkClass, segmentListClass } from "@/components/ui";
import { Link } from "@/i18n/navigation";

/** Links between the asset pages (task G3); the current one is marked for screen readers. */
export function AssetsNav({ current }: { current: "assets" | "contracts" | "licenses" | "scan" }) {
  const t = useTranslations("assets.nav");
  const links = [
    ["assets", "/assets"],
    ["contracts", "/assets/contracts"],
    ["licenses", "/assets/licenses"],
    ["scan", "/assets/scan"],
  ] as const;
  return (
    <nav className="max-w-full overflow-x-auto" aria-label={t("label")}>
      <ul className={segmentListClass}>
        {links.map(([key, href]) => (
          <li key={key}>
            <Link href={href} aria-current={current === key ? "page" : undefined}
              className={segmentLinkClass(current === key)}>
              {t(key)}
            </Link>
          </li>
        ))}
      </ul>
    </nav>
  );
}
