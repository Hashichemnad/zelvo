# Zelvo integration library: package sources

The first connector packages of the integration library (module 27, task X3; product owner decision 20). Each folder is a **package source**: `manifest.json` (key, version, names and the declaration of what the package reads and writes), `content.json` (connectors, monitoring sources, form-field lookups, CRM mappings, scripts, runbooks) and any script files. Task R3 of Phase 4 added the automation platforms (`ansible-automation`, `azure-automation`, `rundeck`) and runbooks in `intune-actions`.

Packages are signed only on the signing computer, with a vendor key whose public half is in `src/api/Zelvo.Licensing/vendor-keys.json`; no signed package and no private key is ever committed:

```bash
zelvo-sign connector --dir library/jira --key zelvo-<id>.private.pem
```

This writes `zelvo-jira-1.0.0.connector`, which customers import in Settings → Integrations → Library. Change a package by raising its `version`; a newer version that asks for more (permissions, hosts, secrets, settings, scripts, runbooks, data written) is approved again. The tests build every source here with a throwaway key and check it needs nothing it does not declare (`LibraryApiTests`). See `docs/architecture/integration-library.md`.
