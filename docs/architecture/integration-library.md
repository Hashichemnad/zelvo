# Integration library (module 27)

Task **X3** builds the integration library (requirements module 27; product owner decisions 20 and 21 of the Phase 3 plan, built as recommended and still open in the plan for confirmation): extra connectors delivered as **signed connector packages** that an administrator imports in Settings → Integrations → Library, the same way as update packages (F4), so they work offline. Each package **declares what it reads and writes**; the administrator approves it before anything is installed. Module 27 is licensed separately (`m27-integration-library`, decision 22): without it the endpoints answer 403 `module-not-licensed` and the lookup job does nothing.

## Code

| Part | Where |
| --- | --- |
| Package format, reader and writer | `Zelvo.Licensing/ConnectorPackage.cs` (`ConnectorPackageManifest`, `ConnectorDeclaration`, `ConnectorPackageReader`, `ConnectorPackageWriter`); signed file type `connector-manifest` |
| Signing tool | `src/tools/Zelvo.SigningTool/ConnectorCommand.cs` (`zelvo-sign connector`) |
| Content model and checks | `Zelvo.Api/Library/LibraryContent.cs` (`LibraryContent`, `LibraryChecks`), `LibraryRunbooks.cs` (runbooks, task R3) |
| Installing, configuring, removing | `Zelvo.Api/Library/LibraryInstaller.cs` |
| Endpoints | `Zelvo.Api/Library/LibraryEndpoints.cs`, `LibrarySetup.cs` |
| Form-field lookups | `Zelvo.Api/Library/FieldLookups.cs` (`FieldLookups`, `LookupJobs`); data list columns `lookup_*` |
| Data | `Zelvo.Data/Library/LibraryEntities.cs`, `ZelvoDbContext.Library.cs`; migration `IntegrationLibrary` |
| Web | Settings → Integrations → Library (`/settings/integrations/library`, `/settings/integrations/library/imports/[id]`, `/settings/integrations/library/[key]`), the lookup form on Settings → Data lists; `src/web/src/components/settings/library`, `src/web/src/components/apps/DataListLookup.tsx`, `src/web/src/lib/library.ts` |
| The first packages | `library/<key>/` (package sources, see `library/README.md`) |

## The package format

A connector package `zelvo-<key>-<version>.connector` is a ZIP in F4's signed format: `manifest.zelvo` (F3's `zelvo-signed/1`, RSA-PSS SHA-256 with a vendor key of `vendor-keys.json`, type `connector-manifest`) and every other file listed in the manifest with its SHA-256 and size; nothing unlisted. The manifest (`zelvo-connector/1`) names the key (the same in every version), version, publisher (Zelvo for Phase 3, decision 20; partner keys later), bilingual name and description, the oldest Zelvo version it needs (`requiresZelvo`) and the **declaration**:

| Declared | Meaning |
| --- | --- |
| `permissions` | Zelvo permissions its scripts act with (integration scopes only) |
| `reads`, `writes` | Kinds of Zelvo records and their fields |
| `hosts` | Outside hosts it calls: exact names or `*.domain` |
| `secrets` | Credentials and script secrets it asks for, kept with `Zelvo.Secrets` |
| `settings` | Values that are not secret (`url`, `host` or `text`), used as `{{settings.key}}` |
| `scripts` | The X1 scripts it runs |
| `actions` | The workflow actions it offers (`connector/operation`) |
| `runbooks` | The runbooks it brings (module 29): what each step uses, hosts, permissions, proposed risk, whether they change systems |

A `url` or `host` setting may be marked `ownHost` (task R3): the address is the customer's own server (an automation platform in their network), which no package can declare. The preview says so next to the hosts, an upgrade that newly marks one asks for more, and the address entered still passes the outgoing-request policy.

`content.json` is **declarative**: REST connectors (E7's connector builder, with `{{settings.key}}` in their address, sign-in, headers, paths and bodies), monitoring sources (E7 and N1: Generic JSON with a mapping, or Alertmanager), **form-field lookups**, CRM status mappings (E7) and, optionally, X1 scripts (their code in their own files, inputs, outputs, hosts, a built-in role narrowed by scopes, secrets and a schedule) and runbooks (see [runbooks.md](runbooks.md), Runbooks in packages).

`zelvo-sign connector --dir <package-source> --key <key> [--out <file>]` builds and signs a package from `manifest.json`, `content.json` and the scripts, on the signing computer only (the vendor key never leaves it). Tests sign packages with throwaway keys at run time.

## Checks

At import (upload of at most 10 MB, or a `.connector` file the operator copied into the updates inbox, `Updates:Directory/inbox`): the vendor key's signature (`connector-unknown-key`, `connector-signature-invalid`), every file against the manifest (`connector-file-mismatch`), the Zelvo version it needs (`connector-zelvo-too-old`), and then the content against its declaration (`LibraryChecks`, 422 `package-invalid` with each problem): each REST connector with E7's own checks after the settings are filled with samples, its credential a declared secret, fixed addresses on declared hosts; monitoring mappings with N1's checks; lookups naming one of the package's GET operations; CRM mappings of CRM kinds and ticket states; scripts with X1's checks (syntax, fields, hosts exact or a declared host setting and on the declared hosts, scopes among the declared permissions, a role of agent, team lead or requester, secrets declared, time limit, schedule), every script declared and every declared script present; settings used are declared; actions are operations of the package. A version must be newer than the installed one (`package-not-newer`; any version once removed). Refusals are audited (`library.import.refused`).

## Preview and approval

A checked package waits (`library_packages`, status Pending; nothing is active). The preview shows the declaration, for an upgrade **what it asks for that the installed version did not** (permissions, hosts, secrets, settings, scripts, runbooks, data written), its connectors and their operations, its scripts with their access, what it makes and **what exists** (an earlier version's item, a script or data list with its key, a CRM connector of that kind), and any problems. The administrator (`integrations.manage`, which integrations never hold) approves with **keep or replace** for each existing item (422 `choices-required` without), or discards it. Approval locks the package row, checks it again and installs it in one transaction (`LibraryInstaller`), recording what it made (`library_items`):

- REST connectors (inactive until configured), monitoring sources with an event rule of their own (inactive), lookups as data lists, scripts as new **approved versions** (source `ConnectorPackage`, inactive; decision 2: approved with the package), CRM status mappings applied to the tenant's CRM connectors of that kind.
- Runbooks (task R3) as **drafts**, never approved with the package.
- The install (`library_installs`) **needs configuring** when it is new or when the declaration asks for more; an upgrade that asks for nothing new keeps its configuration and is switched back on. The earlier version becomes Superseded.

## Configuring

`PUT /library/installs/{key}/configuration` takes the settings and the secrets (only those to set or change). Required settings must be there; `url` settings are HTTPS addresses and `host` settings host names, both on the declared hosts unless the setting is the customer's own host; every connector address after the settings are filled is on a declared host and passes the connectors' outgoing-request policy (`Connectors:Network:*`). Secrets are encrypted with the tenant's key (connector credentials as E7 keeps them, script secrets as X1 keeps them) and never returned or audited. Then everything is switched on: connectors get their settings, monitoring sources a webhook token shown once, scripts their hosts (a host setting becomes the approved version's exact host, checked against the declaration), secrets and schedule, and lookups are read at once. Audited `library.configured` with the setting keys and secret names only.

**Removing** switches every connector, monitoring source and script of the package off and keeps them with their data; lookups keep their items (`library.removed`).

## Form-field lookups (decision 21)

A **lookup** is a data list (K3) whose items the **API** reads from a GET operation of an E7 REST connector, never the browser: the path of the list in the answer, each item's value and English and Arabic labels, and the minutes to keep them (5–1,440). Packages bring their own; administrators make any data list a lookup of any REST connector in Settings → Data lists (`PUT /data-lists/{id}/lookup`, `apps.manage`; "Read again now"). `LookupJobs` reads lookups again when their minutes are up (every minute, `zelvo_library_lookup_tenants()`, advisory lock per tenant); a failed read keeps the items and records the error. Items no longer offered are switched off, never deleted. Dropdown and radio fields that take their options from the list (K3's "Options from") offer the other system's values, and **answers are checked against them again at submission** (K3's `DataListOptions`). Every call is in the integration log (masked).

## The first library packages (decision 20)

Package sources under `library/`, built and signed by Zelvo:

| Package | What it does |
| --- | --- |
| `jira` | Jira Service Management and Jira Software: workflow actions raise an issue (its key kept as the ticket's external reference), comment on it, and read its status and assignee back into the ticket; Jira projects as a lookup |
| `servicenow` | ServiceNow: raise an incident, add work notes, resolve it with Zelvo's resolution and read its state; assignment groups as a lookup |
| `intune-actions` | Microsoft Intune through Graph: find the device named in a change's title, then sync, restart or wipe it from a rule (for example when a change task starts); managed devices as a lookup; from 1.1.0 the runbooks *Sync a managed device* and *Restart a managed device* |
| `successfactors` | SAP SuccessFactors Employee Central: a daily script sends the day's joiners and leavers as C5 proactive events |
| `oracle-hcm` | Oracle HCM Cloud: the same from the HCM REST API |
| `sentinel` | Microsoft Sentinel incidents as N1 alerts through a playbook posting to the source's webhook |
| `ansible-automation` | Red Hat Ansible Automation Platform and AWX (R3): job templates as runbook steps; runbooks *Restart a service* and *Clear a server's disk* |
| `azure-automation` | Azure Automation (R3): the same with the account's runbooks, in Azure or on a hybrid worker |
| `rundeck` | Rundeck (R3): the same with Rundeck jobs |

## Data

Three tables with row-level security (`library_packages`, `library_installs`, `library_items`), the `lookup_*` columns of `data_lists`, script version source `ConnectorPackage`.

## Not built

Partner signing keys (decision 20: later), packages that add workflow rules or forms (K3's app packages do), text fields with lookups (dropdown and radio only), migrating ServiceNow history into Zelvo tickets, and tests against real Jira, ServiceNow, Intune, SuccessFactors, Oracle HCM or Sentinel tenants.
