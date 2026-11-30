# Zelvo SDKs

SDKs of Zelvo's REST API for **.NET** (`Zelvo.Sdk`), **TypeScript and JavaScript** (`@zelvo/sdk`) and **Python** (`zelvo-sdk`). Each is a client generated from the installation's OpenAPI document with [Kiota](https://learn.microsoft.com/openapi/kiota/) (MIT), with a thin layer of Zelvo's own:

- sign-in with an **API key** (`X-Api-Key`) or an **OAuth client** (client credentials; the token is kept until a minute before it expires and fetched again after a 401);
- the **tenant** header `X-Zelvo-Tenant` (leave it out for the installation's default tenant or its own host);
- **problem details as typed errors** with Zelvo's stable code (`validation-failed`, `version-mismatch`, `rate-limited`, `module-not-licensed`, …) and the errors per field;
- **ETags and If-Match**, so a change never overwrites someone else's (412 `version-mismatch`);
- **paging** over `page` and `pageSize` (at most 100);
- **rate-limit back-off**: a request refused with 429 (or 503 with Retry-After) is sent again after the API's `Retry-After` or `RateLimit-Reset`, at most 3 times by default;
- **Standard Webhooks verification** of Zelvo's outgoing webhooks;
- a small client of the **MCP server's tools** (for integrations made AI agents).

Redirects are never followed (a redirect would carry the key to another host). The SDK's version is the Zelvo release it was made from (`zelvo-1.4.0` → `1.4.0`); use the SDK of your installation's release.

## Where to get them

From the install bundle of each release (`sdk/`): `Zelvo.Sdk.<version>.nupkg`, `zelvo-sdk-<version>.tgz`, `zelvo_sdk-<version>-py3-none-any.whl`, with `licenses.json` (every dependency and its licence) and the reference documentation in `sdk/docs/`. Customers with access to Zelvo's private GitHub Packages feeds also get the .NET package from NuGet (`https://nuget.pkg.github.com/<owner>/index.json`) and the npm package (published there as `@<owner>/zelvo-sdk`). GitHub Packages has no Python registry, so the wheel comes with the bundle and the GitHub release.

```bash
dotnet add package Zelvo.Sdk --source ./sdk
```

```bash
npm install ./sdk/zelvo-sdk-1.4.0.tgz
```

```bash
pip install ./sdk/zelvo_sdk-1.4.0-py3-none-any.whl
```

## .NET

```csharp
using Zelvo.Sdk;
using Zelvo.Sdk.Generated.Models;

using var zelvo = ZelvoClient.Create(new ZelvoClientOptions
{
    BaseUrl = new Uri("https://servicedesk.example.ae"),
    Tenant = "acme",
    ApiKey = Environment.GetEnvironmentVariable("ZELVO_API_KEY"),
});

var etag = new ZelvoETag();
var incident = await zelvo.V1.Incidents[id].GetAsync(r => r.CaptureETag(etag));
await zelvo.V1.Incidents[id].PatchAsync(new UpdateIncidentRequest { Title = "Printer on floor 3 jammed" }, r => r.IfMatch(etag));

// Integrations raise incidents through the MCP server (POST /incidents is for people: 403 people-only).
await zelvo.Mcp.CallToolAsync("create_incident", new() { ["title"] = "Printer jammed", ["requesterEmail"] = "sara@example.ae" });

await foreach (var item in ZelvoPaging.AllAsync(
    (page, size, ct) => zelvo.V1.Incidents.GetAsync(r => { r.QueryParameters.Page = page; r.QueryParameters.PageSize = size; }, ct),
    p => p.Items, p => p.TotalCount)) { }

try { … }
catch (ZelvoApiException refused) when (refused.Code == "validation-failed") { /* refused.Errors */ }

var genuine = ZelvoWebhooks.Verify(secret, name => request.Headers[name], body);
```

OAuth clients: `ClientCredentials = new ZelvoClientCredentials(new Uri(tokenUrl), clientId, clientSecret)` instead of `ApiKey`. Targets .NET 8 and later.

## TypeScript and JavaScript

```ts
import { allPages, createZelvoClient, verifyWebhook, webhookHeaders, ZelvoApiError, ZelvoETag } from "@zelvo/sdk";

const zelvo = createZelvoClient({ baseUrl: "https://servicedesk.example.ae", tenant: "acme", apiKey: process.env.ZELVO_API_KEY });
const etag = new ZelvoETag();
const incident = await zelvo.v1.incidents.byId(id).get(etag.capture());
await zelvo.v1.incidents.byId(id).patch({ title: "Printer on floor 3 jammed" }, etag.ifMatch());
await zelvo.mcp.callTool("create_incident", { title: "Printer jammed", requesterEmail: "sara@example.ae" });

for await (const item of allPages((page, pageSize) => zelvo.v1.incidents.get({ queryParameters: { page, pageSize } }))) { }

const genuine = await verifyWebhook(secret, webhookHeaders(request.headers), body);
```

Node.js 20 and later, and browsers (where the API's CORS rules allow). OAuth clients: `clientCredentials: { tokenUrl, clientId, clientSecret }`.

## Python

```python
from zelvo_sdk import ZelvoClient, ZelvoClientOptions, ZelvoETag, if_match, verify_webhook
from zelvo_sdk.generated.models.update_incident_request import UpdateIncidentRequest

async with ZelvoClient(ZelvoClientOptions(base_url="https://servicedesk.example.ae", tenant="acme", api_key=key)) as zelvo:
    etag = ZelvoETag()
    with etag.capture():
        incident = await zelvo.v1.incidents.by_id(incident_id).get()
    await zelvo.v1.incidents.by_id(incident_id).patch(UpdateIncidentRequest(title="Printer on floor 3 jammed"), if_match(etag))
    await zelvo.mcp.call_tool("create_incident", {"title": "Printer jammed", "requesterEmail": "sara@example.ae"})
```

Python 3.10 and later, asynchronous (httpx). OAuth clients: `client_credentials=ZelvoClientCredentials(token_url, client_id, client_secret)`.

## Samples

Each language has three samples: **raise an incident** (through the MCP server's `create_incident` tool, as integrations do; `POST /incidents` is for people), **follow a service request** until it is resolved, and **receive webhooks** with the signature checked first: `dotnet/samples/Zelvo.Sdk.Samples`, `typescript/samples/`, `python/samples/`.

## Building

```bash
sdk/build.sh 1.4.0
```

exports the OpenAPI document from the API (`sdk/export-openapi.sh`), generates the three clients with Kiota (`sdk/generate.sh`; the generated code is never committed), runs each SDK's tests, builds the packages, checks every runtime dependency's licence (`sdk/check-licenses.py`) and known vulnerabilities, and writes the reference documentation, all into `sdk/build/dist`. With `ZELVO_SDK_URL`, `ZELVO_SDK_API_KEY`, `ZELVO_SDK_INCIDENT_ID` (and `ZELVO_SDK_TENANT`) set, each SDK's contract test also runs against that installation (CI: the test installation). See `docs/architecture/sdks.md`.
