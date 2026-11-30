#!/usr/bin/env bash
# Writes Zelvo's OpenAPI document, the source of the SDKs (task X2), to sdk/build/openapi.json:
# publishes the API, starts it in Development with every dependency on a closed port (it serves
# /openapi/v1.json without them) and downloads the document. Needs the .NET SDK and curl.
#   sdk/export-openapi.sh [version]
set -euo pipefail
repo=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
version=${1:-0.0.0-dev}
out="$repo/sdk/build"
work=$(mktemp -d)
pid=""
cleanup() { [[ -n "$pid" ]] && kill "$pid" 2> /dev/null; rm -rf "$work"; }
trap cleanup EXIT
mkdir -p "$out"

dotnet publish "$repo/src/api/Zelvo.Api/Zelvo.Api.csproj" -c Release -o "$work/api" -p:UseAppHost=false --nologo -v quiet
export ASPNETCORE_ENVIRONMENT=Development
export ConnectionStrings__Postgres="Host=127.0.0.1;Port=1;Database=zelvo;Username=zelvo"
export ConnectionStrings__Redis="127.0.0.1:1,abortConnect=false"
export ConnectionStrings__RabbitMq="amqp://127.0.0.1:1/"
export Services__OpenSearch=http://127.0.0.1:1/ Services__KeycloakHealth=http://127.0.0.1:1/
export Identity__PublicUrl=http://127.0.0.1:1 Identity__InternalUrl=http://127.0.0.1:1
port=${ZELVO_EXPORT_PORT:-18190}
(cd "$work/api" && ASPNETCORE_HTTP_PORTS=$port exec dotnet Zelvo.Api.dll > "$work/api.log" 2>&1) &
pid=$!
for _ in $(seq 1 90); do
  curl -sf -o "$work/openapi.json" "http://127.0.0.1:$port/openapi/v1.json" && break
  sleep 1
done
if [[ ! -s "$work/openapi.json" ]]; then
  echo "export-openapi: the API did not serve its OpenAPI document" >&2
  grep -iE 'unhandled|exception' "$work/api.log" | head -20 >&2 || true
  exit 1
fi
# The SDKs carry the release's version; the document says which API they were made from.
python3 - "$work/openapi.json" "$out/openapi.json" "$version" <<'PY'
import json, sys
doc = json.load(open(sys.argv[1]))
doc.setdefault("info", {})["version"] = sys.argv[3]
doc["servers"] = [{"url": "https://zelvo.example", "description": "Your installation's address"}]
json.dump(doc, open(sys.argv[2], "w"), indent=1, ensure_ascii=False)
PY
echo "export-openapi: $(python3 -c "import json,sys;d=json.load(open(sys.argv[1]));print(sum(len(v) for v in d['paths'].values()))" "$out/openapi.json") operations in sdk/build/openapi.json"
