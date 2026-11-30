import type { NextRequest } from "next/server";
import { apiFetch } from "@/lib/api";
import { authConfigFor } from "@/lib/auth/config";

/**
 * Task N3: the public status page's summary as JSON for the host the request came to (its tenant,
 * as F1 decides), open to everyone and kept 30 seconds. No personal data.
 */
export async function GET(request: NextRequest) {
  const config = await authConfigFor(request);
  const response = await apiFetch("/api/v1/public/status", "", config.tenant).catch(() => null);
  return new Response(response ? await response.text() : JSON.stringify({ code: "unavailable" }), {
    status: response?.status ?? 503,
    headers: {
      "Content-Type": "application/json; charset=utf-8",
      "Cache-Control": response?.ok ? "public, max-age=30" : "no-store",
      "X-Content-Type-Options": "nosniff",
    },
  });
}
