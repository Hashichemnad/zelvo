import type { NextRequest } from "next/server";
import { apiFetch } from "@/lib/api";
import { authConfigFor } from "@/lib/auth/config";

/** Task N3: the status page's updates as an Atom feed, `?lang=ar` in Arabic, for the host's tenant. */
export async function GET(request: NextRequest) {
  const lang = request.nextUrl.searchParams.get("lang") === "ar" ? "ar" : "en";
  const config = await authConfigFor(request);
  const response = await apiFetch(`/api/v1/public/status/feed?lang=${lang}`, "", config.tenant, { headers: { Accept: "application/atom+xml" } }).catch(() => null);
  if (!response?.ok) {
    return new Response("Not found", { status: response?.status === 404 ? 404 : 503, headers: { "Content-Type": "text/plain; charset=utf-8", "Cache-Control": "no-store" } });
  }
  return new Response(await response.text(), {
    headers: { "Content-Type": "application/atom+xml; charset=utf-8", "Cache-Control": "public, max-age=30", "X-Content-Type-Options": "nosniff" },
  });
}
