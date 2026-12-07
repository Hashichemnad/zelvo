import { useTranslations } from "next-intl";
import { Link } from "@/i18n/navigation";
import { PageHeader } from "@/components/ui";

export default function NotFound() {
  const t = useTranslations("notFound");

  return (
    <div className="space-y-4">
      <PageHeader title={t("title")} />
      <p>{t("description")}</p>
      <Link href="/" className="font-semibold text-brand underline">
        {t("home")}
      </Link>
    </div>
  );
}
