#!/usr/bin/env bash
# Builds and tests the SDKs of a release (task X2, decision 4) into sdk/build/dist:
#   Zelvo.Sdk.<version>.nupkg, zelvo-sdk-<version>.tgz (npm), zelvo_sdk-<version>-py3-none-any.whl
#   and its sdist, licenses.json (every runtime dependency's licence, checked), and the reference
#   documentation in sdk/build/dist/docs/{dotnet,typescript,python}.
#
#   sdk/build.sh <version> [openapi.json]
# Without a document it runs sdk/export-openapi.sh first. Needs the .NET SDK, Node.js 20+ and
# Python 3.10+. The contract tests run when ZELVO_SDK_URL, ZELVO_SDK_API_KEY, ZELVO_SDK_INCIDENT_ID (and ZELVO_SDK_TENANT)
# name a running installation (CI: the test installation).
set -euo pipefail
sdk=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
version=${1:?usage: sdk/build.sh <version> [openapi.json]}
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$ ]] || { echo "build: '$version' is not a version" >&2; exit 1; }
doc=${2:-}
if [[ -z "$doc" ]]; then
  "$sdk/export-openapi.sh" "$version"
  doc="$sdk/build/openapi.json"
fi
"$sdk/generate.sh" "$doc"
dist="$sdk/build/dist"
rm -rf "$dist" && mkdir -p "$dist/docs/dotnet" "$dist/docs/typescript" "$dist/docs/python"
cp "$doc" "$dist/openapi.json"
# Python versions: 1.2.3, or 1.2.3.dev0 for development builds.
py_version=$(echo "$version" | sed -E 's/^([0-9]+\.[0-9]+\.[0-9]+)-.*$/\1.dev0/')

echo "== .NET"
(cd "$sdk/dotnet" \
  && dotnet test --project Zelvo.Sdk.Tests -c Release -p:ZelvoSdkVersion="$version" \
  && dotnet build samples/Zelvo.Sdk.Samples -c Release -p:ZelvoSdkVersion="$version" --nologo -v quiet \
  && dotnet pack Zelvo.Sdk -c Release -p:ZelvoSdkVersion="$version" -o "$dist" --nologo -v quiet \
  && dotnet list Zelvo.Sdk package --vulnerable --include-transitive | tee /dev/stderr | { ! grep -q "has the following vulnerable packages"; })
python3 "$sdk/check-licenses.py" dotnet "$sdk/dotnet/Zelvo.Sdk/obj/project.assets.json"
python3 "$sdk/xmldoc-to-markdown.py" "$sdk/dotnet/Zelvo.Sdk/bin/Release/net8.0/Zelvo.Sdk.xml" "$dist/docs/dotnet/README.md"

echo "== TypeScript"
(cd "$sdk/typescript" \
  && cp "$sdk/../LICENSE" LICENSE && cp "$sdk/README.md" README.md \
  && npm version "$version" --no-git-tag-version --allow-same-version > /dev/null \
  && npm ci --no-audit --no-fund \
  && npm test \
  && npm audit --omit=dev --audit-level=high \
  && npx typedoc --out "$dist/docs/typescript" --readme none src/index.ts \
  && npm pack --pack-destination "$dist")
python3 "$sdk/check-licenses.py" npm "$sdk/typescript"
(cd "$sdk/typescript" && npm version 0.0.0-dev --no-git-tag-version --allow-same-version > /dev/null)

echo "== Python"
venv="$sdk/build/venv"
python3 -m venv "$venv"
"$venv/bin/pip" install --quiet --upgrade pip build
(cd "$sdk/python" \
  && cp "$sdk/../LICENSE" LICENSE && cp "$sdk/README.md" README.md \
  && sed -i -E "s/^version = \".*\"/version = \"$py_version\"/" pyproject.toml \
  && "$venv/bin/pip" install --quiet -e . \
  && "$venv/bin/python" -m unittest discover -s tests -v \
  && "$venv/bin/python" -m build --outdir "$dist" > /dev/null)
python3 "$sdk/check-licenses.py" python "$venv/bin/python"
(cd "$dist/docs/python" && "$venv/bin/python" -m pydoc -w zelvo_sdk zelvo_sdk.client zelvo_sdk.errors zelvo_sdk.etags zelvo_sdk.paging zelvo_sdk.webhooks zelvo_sdk.mcp > /dev/null)
sed -i -E 's/^version = ".*"/version = "0.0.0.dev0"/' "$sdk/python/pyproject.toml"

(cd "$dist" && find . -maxdepth 1 -type f ! -name SHA256SUMS -print0 | LC_ALL=C sort -z | xargs -0 sha256sum > SHA256SUMS)
echo "build: SDKs $version in sdk/build/dist"
ls -1 "$dist"
