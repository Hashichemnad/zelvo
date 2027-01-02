import type { NextRequest } from "next/server";
import { getSignInMethods } from "@/lib/api";
import { authConfigFor } from "@/lib/auth/config";
import { localeOf, safeReturnTo } from "@/lib/auth/security";
import { startSignIn } from "@/lib/auth/sign-in";

export type { PendingSignIn } from "@/lib/auth/sign-in";

/**
 * Starts sign-in at the tenant's Keycloak realm (authorization code flow with PKCE). With
 * `mfa=1` the user is asked for a second factor (`acr_values=mfa`). Task J3: `action=passkey`
 * asks Keycloak to add a passkey to the signed-in account (`kc_action=webauthn-register-passwordless`).
 * On a client's portal (task T2) the client's own directory signs its people in; a second factor
 * and passkeys stay with Zelvo's own sign-in.
 */
export async function GET(request: NextRequest) {
  const config = (await authConfigFor(request));
  const params = request.nextUrl.searchParams;
  const locale = localeOf(params.get("locale"));
  const mfa = params.get("mfa") === "1";
  const passkey = params.get("action") === "passkey";
  const directory = config.client && !mfa && !passkey ? (await getSignInMethods(config.tenant))?.directory : null;
  return startSignIn(config, {
    locale,
    returnTo: safeReturnTo(params.get("returnTo"), locale),
    mfa,
    ...(passkey ? { action: "webauthn-register-passwordless" as const } : {}),
    ...(directory ? { identityProvider: directory } : {}),
  });
}
