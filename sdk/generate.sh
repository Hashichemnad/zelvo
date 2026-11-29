#!/usr/bin/env bash
# Generates the SDKs' clients (task X2, decision 4) from Zelvo's OpenAPI document with Kiota (MIT,
# the local tool in sdk/.config/dotnet-tools.json): C# into sdk/dotnet/Zelvo.Sdk/Generated,
# TypeScript into sdk/typescript/src/generated and Python into sdk/python/src/zelvo_sdk/generated.
# The generated code is not committed (about 1,800 files a language); CI and the release make it.
#   sdk/generate.sh [openapi.json]     (default: sdk/build/openapi.json from sdk/export-openapi.sh)
set -euo pipefail
sdk=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
doc=${1:-$sdk/build/openapi.json}
[[ -s "$doc" ]] || { echo "generate: $doc is missing; run sdk/export-openapi.sh first" >&2; exit 1; }
cd "$sdk"
dotnet tool restore > /dev/null
kiota() { dotnet kiota generate -d "$doc" --exclude-backward-compatible --clean-output --log-level Error "$@"; }
kiota -l CSharp -c ZelvoApiClient -n Zelvo.Sdk.Generated -o dotnet/Zelvo.Sdk/Generated
kiota -l TypeScript -c ZelvoApiClient -n generated -o typescript/src/generated
kiota -l Python -c ZelvoApiClient -n zelvo_sdk.generated -o python/src/zelvo_sdk/generated
echo "generate: C#, TypeScript and Python clients made from $(basename "$doc")"
