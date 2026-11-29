#!/usr/bin/env bash
# The installation the SDKs' contract tests run against (task X2): PostgreSQL (pgvector, with the
# Compose init script), `migrate`, and the API in Development with its other services absent; then
# an integration of the agent role (incidents.read, incidents.edit) with an API key made here, and
# one incident for it to read and change. Integrations cannot raise incidents through POST
# /incidents (people only), so the incident is written straight into the database.
#
#   eval "$(sdk/contract-installation.sh start)"   # exports ZELVO_SDK_URL, _TENANT, _API_KEY, _INCIDENT_ID
#   sdk/contract-installation.sh stop
# Needs Docker and the .NET SDK.
set -euo pipefail
repo=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
work="$repo/sdk/build/contract"
port=${ZELVO_CONTRACT_PORT:-18300}
db_port=${ZELVO_CONTRACT_DB_PORT:-55433}
container=zelvo-sdk-contract-db

if [[ "${1:-}" == "stop" ]]; then
  [[ -f "$work/api.pid" ]] && kill "$(cat "$work/api.pid")" 2> /dev/null || true
  docker rm -f "$container" > /dev/null 2>&1 || true
  rm -rf "$work"
  exit 0
fi
[[ "${1:-}" == "start" ]] || { echo "usage: $0 start|stop" >&2; exit 2; }

mkdir -p "$work"
owner_pw=$(openssl rand -hex 16) app_pw=$(openssl rand -hex 16) kc_pw=$(openssl rand -hex 16)
docker rm -f "$container" > /dev/null 2>&1 || true
docker run -d --name "$container" -p "127.0.0.1:$db_port:5432" \
  -e POSTGRES_USER=zelvo_owner -e POSTGRES_PASSWORD="$owner_pw" -e POSTGRES_DB=zelvo \
  -e ZELVO_APP_DB_USER=zelvo_app -e ZELVO_APP_DB_PASSWORD="$app_pw" \
  -e KEYCLOAK_DB_USER=keycloak -e KEYCLOAK_DB_PASSWORD="$kc_pw" -e KEYCLOAK_DB=keycloak \
  -v "$repo/deploy/compose/postgres/init:/docker-entrypoint-initdb.d:ro" pgvector/pgvector:pg17 > /dev/null
psql() { docker exec -i "$container" psql -U zelvo_owner -d zelvo -v ON_ERROR_STOP=1 -Atq "$@"; }
for _ in $(seq 1 60); do psql -c "select 1 from pg_roles where rolname = 'zelvo_app'" 2> /dev/null | grep -q 1 && break; sleep 1; done

dotnet publish "$repo/src/api/Zelvo.Api/Zelvo.Api.csproj" -c Release -o "$work/api" -p:UseAppHost=false --nologo -v quiet >&2
export ConnectionStrings__PostgresOwner="Host=127.0.0.1;Port=$db_port;Database=zelvo;Username=zelvo_owner;Password=$owner_pw"
export ConnectionStrings__Postgres="Host=127.0.0.1;Port=$db_port;Database=zelvo;Username=zelvo_app;Password=$app_pw"
export DOTNET_ENVIRONMENT=Development ASPNETCORE_ENVIRONMENT=Development Tenancy__Bootstrap__Slug=default Tenancy__Bootstrap__NameEn=Zelvo Tenancy__Bootstrap__NameAr="زيلفو"
export Identity__PublicUrl=http://127.0.0.1:1 Identity__InternalUrl=http://127.0.0.1:1
(cd "$work/api" && dotnet Zelvo.Api.dll migrate > "$work/migrate.log" 2>&1) || { cat "$work/migrate.log" >&2; exit 1; }

export ConnectionStrings__Redis="127.0.0.1:1,abortConnect=false" ConnectionStrings__RabbitMq="amqp://127.0.0.1:1/"
export Services__OpenSearch=http://127.0.0.1:1/ Services__KeycloakHealth=http://127.0.0.1:1/ Tenancy__DefaultTenant=default
(cd "$work/api" && ASPNETCORE_HTTP_PORTS=$port exec dotnet Zelvo.Api.dll > "$work/api.log" 2>&1) &
echo $! > "$work/api.pid"
for _ in $(seq 1 90); do curl -sf "http://127.0.0.1:$port/api/v1/system/info" > /dev/null && break; sleep 1; done
curl -sf "http://127.0.0.1:$port/api/v1/system/info" > /dev/null || { tail -40 "$work/api.log" >&2; exit 1; }

# The integration's key: zvk_<12 characters>_<secret>, stored as its SHA-256 like Settings → Integrations does.
prefix=$(openssl rand -hex 6)
key="zvk_${prefix}_$(openssl rand -base64 32 | tr '+/' '-_' | tr -d '=\n')"
hash=$(printf '%s' "$key" | sha256sum | cut -d' ' -f1)
requester=$(cat /proc/sys/kernel/random/uuid) incident=$(cat /proc/sys/kernel/random/uuid)
psql <<SQL
INSERT INTO users (id, tenant_id, subject, status, display_name, email, created_at, updated_at)
SELECT '$requester', id, 'sdk-contract-requester', 'Active', 'SDK requester', 'sdk-requester@example.test', now(), now() FROM tenants WHERE slug = 'default';
INSERT INTO user_roles (user_id, role_id, tenant_id) SELECT '$requester', r.id, r.tenant_id FROM roles r JOIN tenants t ON t.id = r.tenant_id WHERE t.slug = 'default' AND r.key = 'requester';
INSERT INTO api_clients (id, tenant_id, kind, name, role_id, scopes, rate_limit_per_minute, status, created_at, updated_at, key_prefix, key_hash)
SELECT gen_random_uuid(), r.tenant_id, 'ApiKey', 'SDK contract tests', r.id, ARRAY['incidents.read', 'incidents.edit'], 600, 'Active', now(), now(), '$prefix', decode('$hash', 'hex')
FROM roles r JOIN tenants t ON t.id = r.tenant_id WHERE t.slug = 'default' AND r.key = 'agent';
INSERT INTO tickets (id, tenant_id, type, number, sequence, title, state, channel, requester_id, reopen_count, created_at, updated_at)
SELECT '$incident', tenant_id, 'Incident', 'INC-900001', 900001, 'SDK contract incident', 'New', 'Api', '$requester', 0, now(), now() FROM users WHERE id = '$requester';
INSERT INTO incidents (ticket_id, tenant_id, impact, urgency, priority, is_major) SELECT id, tenant_id, 2, 2, 3, false FROM tickets WHERE id = '$incident';
SQL
echo "export ZELVO_SDK_URL=http://127.0.0.1:$port ZELVO_SDK_TENANT=default ZELVO_SDK_API_KEY=$key ZELVO_SDK_INCIDENT_ID=$incident"
