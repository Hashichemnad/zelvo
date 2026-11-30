# SDKs for .NET, TypeScript and Python (module 28, task X2)

Product owner decision 4 of the Phase 3 plan (approved 2026-11-29): **Kiota** (MIT) for all three languages plus a thin hand-written layer, shipped in the install bundle and on the private GitHub Packages feeds; public nuget.org, npm and PyPI later, when the repository's private status allows. The user-facing guide is `sdk/README.md`.

## Layout

| Path | What it is |
| --- | --- |
| `sdk/export-openapi.sh` | Publishes the API, starts it in Development with every dependency on a closed port and downloads `/openapi/v1.json` into `sdk/build/openapi.json` (version set to the release's). |
| `sdk/generate.sh` | Kiota 1.39.0 (local tool in `sdk/.config/dotnet-tools.json`) generates C#, TypeScript and Python clients (`ZelvoApiClient`) from the document. About 1,800 files and 15 MB per language: **never committed** (`sdk/.gitignore`); CI and the release make them. |
| `sdk/dotnet/Zelvo.Sdk` | .NET 8+ package `Zelvo.Sdk` (`Microsoft.Kiota.Bundle` 2.2.0): `ZelvoClient`, `ZelvoHandler`, `ZelvoApiException`, `ZelvoETag`, `ZelvoPaging`, `ZelvoWebhooks`, `ZelvoMcpClient`. Outside `Zelvo.slnx` (it needs the generated client); its build fails with a clear message without it. |
| `sdk/dotnet/Zelvo.Sdk.Tests` | Unit tests with an in-memory server and the contract test. |
| `sdk/typescript` | npm package `@zelvo/sdk` (ES modules, Node.js 20+ and browsers; the Kiota preview.113 packages): `createZelvoClient`, `createZelvoFetch`, `ZelvoApiError`, `ZelvoETag`, `ifMatch`, `allPages`, `verifyWebhook`, `webhookHeaders`, `ZelvoMcpClient`; tests with `node --test`. |
| `sdk/python` | Wheel and sdist `zelvo-sdk` (Python 3.10+, asynchronous, httpx, `microsoft-kiota-bundle` 1.18.0): `ZelvoClient`, `ZelvoTransport`, `ZelvoApiError`, `ZelvoETag`, `if_match`, `all_pages`, `verify_webhook`, `ZelvoMcpClient`; tests with `unittest`. |
| `sdk/*/samples` | Raise an incident, follow a service request, receive webhooks, in each language. |
| `sdk/build.sh <version>` | Export (unless a document is given), generate, test (unit and contract), build the samples, pack, check licences and known vulnerabilities, write the reference documentation; everything into `sdk/build/dist`. |
| `sdk/contract-installation.sh start/stop` | The installation the contract tests run against (below). |
| `sdk/check-licenses.py` | Every runtime dependency of each SDK and its licence (NuGet `project.assets.json` and nuspec, `npm ls`, Python metadata) into `licenses.json`; fails on any licence outside the allowed list (MIT, Apache-2.0, BSD, ISC, 0BSD, PSF, MPL-2.0, Unlicense, CC0). Today: 10 NuGet, 10 npm and 19 Python packages, all MIT, Apache-2.0, BSD-3-Clause, 0BSD or PSF-2.0, and certifi (MPL-2.0, file-level copyleft, unmodified). |
| `sdk/xmldoc-to-markdown.py` | The .NET layer's reference (from the XML documentation) as Markdown; TypeScript's with TypeDoc, Python's with pydoc. |

## The hand-written layer

The same in every language, under the generated client so every operation gets it:

- **Sign-in:** an API key in `X-Api-Key`, or OAuth client credentials (token from the tenant realm's token URL, kept until a minute before `expires_in`, fetched again once after a 401). Kiota's own authentication provider is anonymous; Zelvo's handler (.NET `DelegatingHandler`, TypeScript `fetch`, Python httpx transport) signs every request, the MCP client's too.
- **Tenant:** `X-Zelvo-Tenant` when given.
- **Retries:** 429, and 503 with `Retry-After` (activation mode, demo reset), are sent again after `Retry-After` (seconds or a date), else `RateLimit-Reset`, else 1, 2, 4 … seconds, capped (60 s by default), at most 3 times by default; bodies are buffered so a retry sends the same bytes. Kiota's own retry handler is left out.
- **Redirects:** never followed (Kiota's redirect handler is left out and the HTTP clients do not follow them): a redirect would carry the key or token to another host.
- **Errors:** every refusal (other than 304) becomes the typed error with the status, Zelvo's `code`, `title`, `detail`, `errors` per field and the body (at most 64 KB).
- **ETags:** `ZelvoETag` captures the answer's ETag (Kiota's headers inspection option in .NET and TypeScript; a context variable in Python) and `IfMatch`/`ifMatch`/`if_match` sends it; 412 `version-mismatch` is `IsVersionMismatch`/`versionMismatch`/`version_mismatch`.
- **Paging:** `page` from 1 and `pageSize` up to 100 until fewer items than a page or `totalCount` are returned.
- **Webhooks:** Standard Webhooks, as `WebhookSigner` signs them: `v1,` + base64 HMAC-SHA256 over `{id}.{timestamp}.{body}`, keyed with the base64-decoded bytes after `whsec_`, any of the space-separated signatures, within 5 minutes either way, compared in constant time.
- **MCP:** `tools/list` and `tools/call` as JSON-RPC over Streamable HTTP to `/api/v1/mcp`, answers as JSON or Server-Sent Events. Integrations **raise incidents through the MCP tool `create_incident`** (an AI agent integration, possibly waiting for approval): `POST /incidents` is for people (403 `people-only`), as the samples and the contract tests show.

## Tests

Each SDK has unit tests against an in-memory server (key and tenant headers, typed answers and the exact URL, problem details, retries and their limit, client credentials with refresh, ETags and If-Match, paging, webhook signatures made with the platform's own HMAC, MCP over JSON and SSE): .NET 10, TypeScript 9, Python 9.

The **contract test** of each SDK runs when `ZELVO_SDK_URL`, `ZELVO_SDK_API_KEY` and `ZELVO_SDK_INCIDENT_ID` (and `ZELVO_SDK_TENANT`) are set: system information, an incident read with its ETag, changed with If-Match, refused with 412 on the stale ETag, a 404 for an unknown incident, 403 `people-only` for raising one, and paging over the list. `sdk/contract-installation.sh start` provides that installation: PostgreSQL (pgvector with the Compose init script) in Docker, `migrate`, the real API in Development with its other services absent, and, written straight into the database like Settings → Integrations would make them, an integration of the agent role with `incidents.read` and `incidents.edit` and its API key (SHA-256 stored, the key generated at run time), a requester and one incident. The full test installation (`make test-installation`) needs Keycloak and a person's session to make keys and incidents; this lighter installation runs the same API code and is what CI uses.

## CI, release and distribution

- CI job **SDKs** (`ci.yml`): the contract installation, `sdk/build.sh 0.0.0-ci.<run>`, a CycloneDX SBOM of `sdk/build/dist` (`anchore/sbom-action`), the dist as an artifact for 7 days. The scripts are in the shellcheck step.
- Release job **sdks** (`release.yml`): the same with the release's version (`zelvo-x.y.z` → `x.y.z`), then `dotnet nuget push` to `https://nuget.pkg.github.com/<owner>/index.json` and `npm publish` to `npm.pkg.github.com` as `@<owner>/zelvo-sdk` (GitHub's npm registry needs the owner's scope; the tarball in the bundle stays `@zelvo/sdk`). **GitHub Packages has no Python registry**: the wheel ships in the install bundle only (for the product owner: a PyPI-compatible private index or the GitHub release's assets if wanted).
- **Install bundle:** `scripts/release/bundle.sh` copies the `sdks` artifact into `sdk/` (packages, `openapi.json`, `licenses.json`, `sbom.cdx.json`, `docs/`, `SHA256SUMS`), covered by the bundle's `SHA256SUMS`.
- **Dependabot:** `/sdk/typescript` (npm) and `/sdk/python` (pip) are watched; the Kiota libraries are held in every ecosystem because they follow the generator, upgraded together by hand.

## Not done here

Public registries (decision 4: later). Synchronous Python API. The SDKs are not part of a licensed module of their own (they call the API, which applies the licence). Packages are not signed yet (the bundle's checksums and the signed release manifest cover the bundle; NuGet and npm signing for the product owner).
