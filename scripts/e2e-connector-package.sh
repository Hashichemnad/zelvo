#!/usr/bin/env bash
# Task M4: prepares the connector package journey of the end-to-end tests (tests/e2e/specs/phase3.spec.ts).
# Makes a throwaway signing key outside the working tree, signs the library's Jira and Ansible packages with it,
# and adds the key's public half to deploy/compose/.env as the installation's development key
# (ZELVO_DEV_SIGNING_KEY_ID, ZELVO_DEV_SIGNING_PUBLIC_KEY), so a demo started afterwards (make demo)
# trusts the package. Prints the package's path for E2E_CONNECTOR_PACKAGE.
#
#   scripts/e2e-connector-package.sh <directory outside the repository>
#
# The private key and its passphrase never leave the given directory and this run; nothing is committed.
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
out="${1:?Give a directory outside the repository for the throwaway key and the package}"
mkdir -p "$out"
out="$(cd "$out" && pwd)"
case "$out/" in
  "$root"/*) echo "The directory must be outside the repository: $out" >&2; exit 1 ;;
esac

env_file="$root/deploy/compose/.env"
# A fresh checkout (CI) has no .env yet: scripts/dev-up.sh adds every other setting to it with its own
# random passwords on the next make demo, and keeps the key written here.
if [[ ! -f "$env_file" ]]; then
  (umask 077 && : > "$env_file")
fi

# A passphrase made for this run only.
ZELVO_SIGNING_PASSPHRASE="$(head -c 24 /dev/urandom | od -An -tx1 | tr -d ' \n')"
export ZELVO_SIGNING_PASSPHRASE
key_id="e2e-$(date +%s)"
tool=(dotnet run --project "$root/src/tools/Zelvo.SigningTool" -c Release --)

"${tool[@]}" keygen --out "$out" --id "$key_id" >/dev/null
"${tool[@]}" connector --dir "$root/library/jira" --key "$out/$key_id.private.pem" --out "$out/jira.connector" >/dev/null
# Task R3: a package with runbooks, beside it (tests/e2e/specs/phase4.spec.ts).
"${tool[@]}" connector --dir "$root/library/ansible-automation" --key "$out/$key_id.private.pem" --out "$out/ansible-automation.connector" >/dev/null

public_key="$(python3 -c 'import json,sys; print(json.load(open(sys.argv[1]))["publicKey"])' "$out/$key_id.public.json")"
# Replace an earlier run's development key.
sed -i '/^ZELVO_DEV_SIGNING_KEY_ID=/d;/^ZELVO_DEV_SIGNING_PUBLIC_KEY=/d' "$env_file"
printf 'ZELVO_DEV_SIGNING_KEY_ID=%s\nZELVO_DEV_SIGNING_PUBLIC_KEY=%s\n' "$key_id" "$public_key" >> "$env_file"
echo "$out/jira.connector"
