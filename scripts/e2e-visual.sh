#!/usr/bin/env bash
# UI redesign task U6: runs the visual-regression screenshots (tests/e2e/visual) against the running
# demo installation inside the Playwright container, the same image in CI and on a developer's
# machine, so the browser and the system fonts are the same and baselines compare pixel for pixel.
#
#   scripts/e2e-visual.sh                       compare with the committed baselines
#   scripts/e2e-visual.sh --update-snapshots    make new baselines (commit them in a pull request
#                                               that shows the new images; decision 8 of the plan)
#
# Any other arguments go to `playwright test`. BASE_URL defaults to the demo's web port.
# E2E_VISUAL_DOCKER_ARGS adds options to `docker run` (for example a proxy and its CA on a
# machine that reaches the npm registry only through one).
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
version="$(node -p "require('$root/tests/e2e/package-lock.json').packages['node_modules/@playwright/test'].version")"
image="mcr.microsoft.com/playwright:v${version}-noble"

# shellcheck disable=SC2086
exec docker run --rm --network host --ipc host \
  -v "$root/tests/e2e:/e2e" -w /e2e \
  -e E2E_VISUAL=1 -e CI="${CI:-}" -e BASE_URL="${BASE_URL:-http://localhost:3000}" \
  -e E2E_DEMO_TENANT="${E2E_DEMO_TENANT:-demo-municipality}" -e E2E_PAGE_INTERVAL_MS="${E2E_PAGE_INTERVAL_MS:-1200}" \
  ${E2E_VISUAL_DOCKER_ARGS:-} \
  "$image" bash -c 'npm ci --no-audit --no-fund >/dev/null && npx playwright test "$@"' playwright "$@"
