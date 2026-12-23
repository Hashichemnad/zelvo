# ISO/IEC 27001:2022 Annex A mapping (module 32, task Q1)

Evidence **from this repository** for the Zelvo company's own ISO/IEC 27001 certification (decision 21 of the Phase 4 plan, built as recommended, still open for the product owner's confirmation): the product's security controls and the way Zelvo is developed and released. The company's **information security management system** itself (scope, policies, risk assessment and treatment, statement of applicability, people, premises, suppliers, internal audit, the certification body) is **kept by the company outside this repository**.

**Scope note.** Zelvo is sold as a one-time license and **hosted by each customer on its own servers** (GOV-4). The Zelvo company does not host customers' data, so the company's ISMS covers designing, building, signing and releasing the software, the signing keys, and any support work. Controls about running production for customers are the customer's; the product gives customers the means, which this mapping notes because customers' auditors ask for it too.

**Owner**: **Company** (the company's ISMS, outside the repository), **Development** (evidence in this repository: the way Zelvo is built and released), **Product** (a control built into Zelvo, evidence for both the company and customers), **Customer** (the customer's installation; the product provides the means).

## 5 Organizational controls

| Control | Owner | Evidence in this repository | Notes |
| --- | --- | --- | --- |
| 5.1 Policies for information security | Company | `CLAUDE.md` (security rules every task follows), `docs/architecture/security-baseline.md` | Company policies outside the repository |
| 5.2 Information security roles and responsibilities | Company | `CLAUDE.md` § How we work: the product owner reviews and approves all work | — |
| 5.3 Segregation of duties | Development, Product | Pull requests approved by the product owner before merge; release signing in a protected GitHub environment (`release.yml`, environment `release`); licence signing only on the product owner's computer (`zelvo-sign`). In the product: four-eyes rules for articles, services, scripts, app imports and changes (`AccessControlApiTests`, `ScriptApiTests`) | — |
| 5.4 Management responsibilities | Company | — | — |
| 5.5 Contact with authorities | Company | — | — |
| 5.6 Contact with special interest groups | Company | Advisories followed through Dependabot, CodeQL and Grype | — |
| 5.7 Threat intelligence | Development | Dependabot, Grype image scans, CodeQL, the dependency audit with dated exceptions (`src/web/audit-exceptions.json`) | — |
| 5.8 Information security in project management | Development | Each task's plan reads the requirement first; every task updates the ASVS L2 checklist rows it touches (`docs/security/asvs-l2-checklist.md`); security decisions recorded in `CLAUDE.md` § Decisions log | — |
| 5.9 Inventory of information and other associated assets | Development, Product | Third-party components and licences (`docs/security/components.md`), SBOMs per image (CI), crypto inventory (`crypto-inventory.md`), data protection levels (`data-protection-levels.md`). In the product: CMDB and asset management (G1–G3) | — |
| 5.10 Acceptable use of information and other associated assets | Company | — | — |
| 5.11 Return of assets | Company | — | — |
| 5.12 Classification of information | Development, Product | `docs/security/data-protection-levels.md`; personal-data fields marked and masked (`[SensitiveData]`, `[AuditLengthOnly]`, C1 personal answers) | — |
| 5.13 Labelling of information | Product | Personal-data fields labelled in forms; hidden watermark marks in exports (`InstallationMark`) | — |
| 5.14 Information transfer | Product | TLS 1.3 between services (`docs/architecture/communications.md`), signed webhooks, outgoing-request policy | — |
| 5.15 Access control | Product | Roles and permissions as data, field-level access, tenant isolation by row-level security (`TenantIsolationTests`) | — |
| 5.16 Identity management | Product | One Keycloak realm per tenant, directory sync, disabling ends sessions (`docs/architecture/identity-access.md`) | — |
| 5.17 Authentication information | Product, Development | Password rules (common-password blocklist, context words, optional breached-password check), passkeys, MFA for staff; secrets never committed (Gitleaks in CI), tests never contain secret-looking literals | — |
| 5.18 Access rights | Product | Roles reviewed in Settings → Roles; integrations can never hold administrative permissions | — |
| 5.19 Information security in supplier relationships | Company | Components and their licences reviewed before adoption (`components.md`, decisions log) | — |
| 5.20 Addressing information security within supplier agreements | Company | — | — |
| 5.21 Managing information security in the ICT supply chain | Development | Pinned dependency versions (central package management, lock files), Dependabot, SBOM, Grype, image signatures with cosign and Zelvo's own key, signed release manifest checked by every service at start-up (`docs/architecture/release.md`) | — |
| 5.22 Monitoring, review and change management of supplier services | Development | Dependabot pull requests reviewed and taken by hand where needed (decisions log) | — |
| 5.23 Information security for use of cloud services | Company | GitHub (repository, CI, container registry) is the company's cloud service; release keys held in GitHub environments | — |
| 5.24 Information security incident management planning and preparation | Company, Product | Product: incident, major incident and post-incident review features customers use (Q3 adds an information security incident flag, `docs/certification/gap-list.md` G-05) | — |
| 5.25 Assessment and decision on information security events | Product | Security events logged and counted (`SecurityEventMiddleware`, `zelvo.security.refused`), Grafana alert rules (`observability.md`) | — |
| 5.26 Response to information security incidents | Company | — | — |
| 5.27 Learning from information security incidents | Company, Product | Post-incident reviews and the improvement register in the product | — |
| 5.28 Collection of evidence | Product | Append-only, hash-chained audit log with verification (`AuditLogTests`) | — |
| 5.29 Information security during disruption | Customer | Backups, point-in-time restore and drills (`backup-restore.md`) | — |
| 5.30 ICT readiness for business continuity | Customer, Development | Helm with autoscaling and disruption budgets; signed offline update packages with automatic rollback (`updates.md`) | — |
| 5.31 Legal, statutory, regulatory and contractual requirements | Company, Product | UAE PDPL mapping (`uae-pdpl-mapping.md`), UAE IA mapping (`uae-ia-mapping.md`) | — |
| 5.32 Intellectual property rights | Development | Licences of every component (`components.md`), the SDKs' licence check (`sdk/check-licenses.py`), proprietary licence of Zelvo | — |
| 5.33 Protection of records | Product | Audit log cannot be changed or deleted by the application role; retention periods (F5) | — |
| 5.34 Privacy and protection of PII | Product | Privacy notice and consent, data subject requests, erasure, masking before AI, wellbeing impact note (`privacy.md`, `wellbeing-dpia.md`) | — |
| 5.35 Independent review of information security | Company | External penetration test once after all four phases (`docs/release-readiness/pentest-pack.md`) | — |
| 5.36 Compliance with policies, rules and standards | Development | ASVS L2 checklist kept per task; WCAG audit in CI | — |
| 5.37 Documented operating procedures | Development | Install, update, backup and restore guides (`release.md`, `updates.md`, `backup-restore.md`, `load-test-guide.md`) | — |

## 6 People controls

| Control | Owner | Evidence in this repository | Notes |
| --- | --- | --- | --- |
| 6.1 Screening | Company | — | — |
| 6.2 Terms and conditions of employment | Company | — | — |
| 6.3 Information security awareness, education and training | Company | — | — |
| 6.4 Disciplinary process | Company | — | — |
| 6.5 Responsibilities after termination or change of employment | Company | — | — |
| 6.6 Confidentiality or non-disclosure agreements | Company | — | — |
| 6.7 Remote working | Company | Development runs in isolated cloud sessions; no secrets in the repository | — |
| 6.8 Information security event reporting | Company, Product | Product: security events in the service log and audit (`access.denied`, `access.unauthenticated`) | — |

## 7 Physical controls

Controls 7.1–7.14 (physical security perimeters, physical entry, securing offices, physical security monitoring, protecting against physical and environmental threats, working in secure areas, clear desk and clear screen, equipment siting, assets off-premises, storage media, supporting utilities, cabling, equipment maintenance, secure disposal or re-use) are **Company** controls for its premises and equipment, and **Customer** controls for the servers Zelvo runs on (GOV-4). The repository holds no evidence for them, except: 7.10 storage media and 7.14 disposal: the product's backups are encrypted (pgBackRest) and stored secrets are encrypted at rest (`secrets-encryption.md`).

## 8 Technological controls

| Control | Owner | Evidence in this repository | Notes |
| --- | --- | --- | --- |
| 8.1 User endpoint devices | Company, Product | Product: the installable app keeps only the requester's own data offline and clears it at sign-out (`installable-app.md`) | — |
| 8.2 Privileged access rights | Product, Development | Tenant administrator permissions never given to integrations; Keycloak admin console not published in hardened installs; release and signing keys only in protected places | — |
| 8.3 Information access restriction | Product | Row-level security, per-type permissions, field rules, readers on search documents | — |
| 8.4 Access to source code | Company, Development | Private GitHub repository once development is complete (decision 2026-11-25); branches per task, pull requests reviewed | — |
| 8.5 Secure authentication | Product | MFA for staff (`acr=mfa`), passkeys, UAE PASS, session limits (`identity-access.md`, `PasskeyApiTests`, `PasswordPolicyTests`) | — |
| 8.6 Capacity management | Development, Customer | Load-test scripts and guide with server sizes (`tests/load`, `load-test-guide.md`) | — |
| 8.7 Protection against malware | Product | ClamAV scan of every upload before download, private definition mirror (`MalwareDefinitionTests`) | — |
| 8.8 Management of technical vulnerabilities | Development | CodeQL, Grype, Dependabot, dependency audit; remediation time frames (`components.md`); ASVS L2; penetration test before go-live | — |
| 8.9 Configuration management | Development, Product | Infrastructure as code (Compose, Helm with security rules checked in CI); hardened Compose; settings changes audited | — |
| 8.10 Information deletion | Product | Erasure and retention (F5), purges of logs, exports and relayed co-browse data (`privacy.md`, `recording-cobrowse.md`) | — |
| 8.11 Data masking | Product | Personal data masked in the audit log, integration log and before AI; co-browse masked at the source | — |
| 8.12 Data leakage prevention | Product | Outgoing-request policy (allowed hosts, no private networks unless allowed), CSP, no telemetry with personal data | — |
| 8.13 Information backup | Customer, Product | pgBackRest continuous archiving, encrypted backups, restore drill script (`backup-restore.md`, CI drill job) | — |
| 8.14 Redundancy of information processing facilities | Customer | Helm chart with several replicas and disruption budgets | — |
| 8.15 Logging | Product | Logging inventory (`logging-inventory.md`); audit log; Loki | — |
| 8.16 Monitoring activities | Product | OpenTelemetry, Prometheus, Grafana alert rules, release component monitor (`observability.md`) | — |
| 8.17 Clock synchronization | Customer | Times stored in UTC; hosts' time sources are the customer's | — |
| 8.18 Use of privileged utility programs | Product | Containers run read-only, capabilities dropped, no-new-privileges; the updater is the only service with the Docker socket | — |
| 8.19 Installation of software on operational systems | Product | Only signed update packages are installed, with backup and automatic rollback (`UpdatePackageTests`) | — |
| 8.20 Networks security | Product | Only the proxy published; network policies in Helm; the script runner on an internal network | — |
| 8.21 Security of network services | Product | TLS 1.3 to PostgreSQL, Valkey, RabbitMQ, OpenSearch (`ServiceTransportSecurityTests`) | — |
| 8.22 Segregation of networks | Product | Compose networks and Helm network policies | — |
| 8.23 Web filtering | Customer | — | — |
| 8.24 Use of cryptography | Product, Development | `crypto-inventory.md`; AES-256-GCM data keys wrapped by a master key or Vault Transit; RSA-4096 licence signatures; cosign ECDSA P-256 | — |
| 8.25 Secure development life cycle | Development | `CLAUDE.md` § How we work and Rules; plan, build with tests, CI, review, Docker Compose run; ASVS rows per task | — |
| 8.26 Application security requirements | Development | ASVS L2 checklist (`asvs-l2-checklist.md`) with an index of every endpoint group per phase | — |
| 8.27 Secure system architecture and engineering principles | Development | `security-baseline.md`, `communications.md`, architecture notes per module | — |
| 8.28 Secure coding | Development | Parameterised queries only, input validated on the server, output encoded, CSRF protection, CodeQL, warnings as errors | — |
| 8.29 Security testing in development and acceptance | Development | API tests against real PostgreSQL, tenant isolation guard test for every table, e2e and accessibility tests, penetration test pack | — |
| 8.30 Outsourced development | Company | Code is written by Claude Code under the product owner's review; no other outsourced development | — |
| 8.31 Separation of development, test and production environments | Development, Product | Development Compose, test installation profile (`make test-installation`), demo profile, hardened production Compose and Helm | — |
| 8.32 Change management | Development | One task per branch, pull requests with what was built and how to test, CI required; releases signed | — |
| 8.33 Test information | Development | Tests generate secrets and keys at run time; demo data is fictional; no customer data in tests | — |
| 8.34 Protection of information systems during audit testing | Company | Penetration test rules of engagement (`pentest-pack.md`) | — |

## Keeping it current

Update the rows a task touches, as with the ASVS checklist. The company's statement of applicability refers to this file for the **Development** and **Product** rows.
