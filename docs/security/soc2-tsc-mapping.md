# SOC 2 trust services criteria mapping (module 32, task Q1)

Evidence **from this repository** for a SOC 2 examination of the Zelvo company (decision 21 of the Phase 4 plan, built as recommended, still open for the product owner's confirmation), against the AICPA **2017 Trust Services Criteria (revised points of focus, 2022)**. The company's own control environment (governance, people, risk assessment, vendors, the service auditor) is **kept by the company outside this repository**.

**System description in short.** Zelvo is licensed software that each customer **hosts on its own servers** (GOV-4); the Zelvo company does not store or process customers' data. The system a SOC 2 report would describe is therefore the company's **software development, build, signing and release system** and its support process: source code on GitHub, CI on GitHub Actions, release images in the private GitHub Container Registry, signing keys, offline install bundles and update packages, and the licence signing computer. The product's own controls are listed where they let a customer meet a criterion in its installation.

**Owner**: **Company** (outside the repository), **Development** (evidence here: how Zelvo is built and released), **Product** (built into Zelvo), **Customer** (the customer's installation).

## Common criteria (security)

| Criterion | Owner | Evidence in this repository |
| --- | --- | --- |
| CC1.1–CC1.5 Control environment (integrity and ethics, oversight, structure, competence, accountability) | Company | `CLAUDE.md` § How we work: the product owner reviews and approves all work, phases approved before the next starts |
| CC2.1 Information to support internal control | Development | Decisions log in `CLAUDE.md`; architecture notes per module (`docs/architecture`); Progress kept per task |
| CC2.2 Internal communication | Development | Pull requests describe what was built, requirements covered, how to test and what was left out |
| CC2.3 External communication | Company, Development | Release notes in signed update packages (bilingual, `updates.md`); security documentation for customers (`docs/security`) |
| CC3.1–CC3.4 Risk assessment (objectives, risks, fraud, changes) | Company, Development | Threat model and security baseline (`security-baseline.md`); ASVS L2 checklist with status per requirement; penetration test pack with trust boundaries and known gaps (`pentest-pack.md`) |
| CC4.1 Ongoing and separate evaluations | Development | CI on every push and pull request (build, tests, e2e, accessibility, CodeQL, Grype, Gitleaks, SBOM, visual regression); external penetration test before go-live |
| CC4.2 Communicating deficiencies | Development | Findings recorded as open ASVS rows and maintenance tasks (M1–M4); known gaps listed in the penetration test pack |
| CC5.1–CC5.3 Control activities, technology controls, policies | Development | Rules every task follows (`CLAUDE.md` § Rules: secrets, tenant isolation, audit, masking, tests); CI checks that enforce them (logical CSS properties test, permission label tests, tenant isolation guard test, Caddy security directive check, obfuscation check, Compose image check) |
| CC6.1 Logical access security (software, infrastructure, architecture) | Product, Development | Product: Keycloak realm per tenant, roles and permissions, row-level security (`identity-access.md`, `TenantIsolationTests`). Development: release signing key in the protected GitHub environment `release`; licence signing key generated and kept only on the product owner's computer, never in a git working tree (`zelvo-sign`, `SigningToolTests`) |
| CC6.2 Registration and authorisation of users | Product | Users created by administrators, directory sync, first administrator by one-time setup link (`HardenedInstallTests`) |
| CC6.3 Role-based access, least privilege, segregation | Product, Development | Six personas, custom roles, four-eyes rules; integrations never hold administrative permissions; one least-privilege user per backing service |
| CC6.4 Physical access | Company, Customer | — |
| CC6.5 Disposal of assets | Product | Erasure and retention, purges of logs and exports, co-browse relays deleted at the end of a session |
| CC6.6 Threats from outside the system boundary | Product | Only the proxy published, HSTS, CSP with nonces, rate limits, outgoing-request policy, internal routes not routed (`communications.md`) |
| CC6.7 Transmission of information | Product | TLS 1.3 between all services; signed webhooks; signed update packages |
| CC6.8 Unauthorised or malicious software | Product, Development | ClamAV scanning; signed images and release manifest checked at start-up, tamper detection (`ReleaseIntegrityTests`); scripts only in the locked-down runner after four-eyes approval |
| CC7.1 Detection of configuration changes and vulnerabilities | Development, Product | Dependabot, Grype, CodeQL; the updater compares running images with the manifest every 10 minutes |
| CC7.2 Monitoring for anomalies | Product | Security events metric and audit (`SecurityEventMiddleware`), Grafana alert rules, Keycloak realm events |
| CC7.3 Evaluation of security events | Company, Product | Product: post-incident reviews; information security incident flag proposed (`docs/certification/gap-list.md` G-05) |
| CC7.4 Incident response | Company | — |
| CC7.5 Recovery from incidents | Product, Customer | Backups and point-in-time restore with a drill; update rollback |
| CC8.1 Change management (authorise, design, test, approve, implement) | Development | One task per branch; pull request per task with tests; CI required; product owner approval; release by tag through `release.yml` with SBOM, scan, signatures and the signed manifest; database changes only through migrations |
| CC9.1 Business disruption risk mitigation | Company | — |
| CC9.2 Vendor and business partner risk | Company, Development | Components and licences reviewed before use (`components.md`); SDK licence check; Dependabot |

## Availability

| Criterion | Owner | Evidence in this repository |
| --- | --- | --- |
| A1.1 Capacity | Development, Customer | Server sizes and load-test guide (`load-test-guide.md`), k6 scripts (`tests/load`) |
| A1.2 Environmental protections, backup and recovery infrastructure | Customer, Product | pgBackRest backups kept 35 days, encrypted; Helm replicas and disruption budgets |
| A1.3 Recovery plan testing | Product | Restore drill script and the CI job "Hardened install from a bundle, backup and restore drill" |

## Confidentiality

| Criterion | Owner | Evidence in this repository |
| --- | --- | --- |
| C1.1 Identify and maintain confidential information | Development, Product | Data protection levels (`data-protection-levels.md`); stored secrets encrypted at rest (`secrets-encryption.md`); the obfuscated release build with its mapping kept apart |
| C1.2 Dispose of confidential information | Product | Retention periods and purges (`privacy.md`) |

## Processing integrity

| Criterion | Owner | Evidence in this repository |
| --- | --- | --- |
| PI1.1 Quality information about processing objectives | Development | Requirements (`docs/requirements.md`) and build plans per phase |
| PI1.2 Inputs complete and accurate | Product | Server-side validation of every input with problem details; the form engine's checks shared by C# and TypeScript (`tests/shared/form-cases.json`) |
| PI1.3 Processing complete and accurate | Product | Transactional outboxes (search, notifications, webhooks, connectors) written with the change; payments counted once under a row lock (`PaymentApiTests`) |
| PI1.4 Outputs complete, accurate, timely | Product | Reports from aggregate SQL under row-level security; signed exports with hidden watermark marks |
| PI1.5 Storage of inputs, items in processing and outputs | Product | Audit log, version history of articles, services and forms |

## Privacy

The privacy criteria (P1–P8) apply to personal data the **customer** processes in its installation; the Zelvo company processes none. The product's support for them is mapped in `uae-pdpl-mapping.md`: notice and consent (P1, P2), collection limited to the forms' fields (P3), use, retention and disposal (P4), access and correction through data subject requests (P5), disclosure through masking before AI and integrations (P6), quality (P7) and monitoring through the audit log (P8).

## Keeping it current

Update the rows a task touches. The service auditor's request list is answered from these rows for **Development** and **Product**, and from the company's records for **Company**.
