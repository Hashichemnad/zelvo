.PHONY: up down reset logs demo demo-down demo-wipe test-installation test-installation-down test-installation-wipe test test-api test-keycloak test-web e2e e2e-demo e2e-visual e2e-visual-update e2e-themes

up: ## Build and start the whole stack (creates deploy/compose/.env on first run)
	./scripts/dev-up.sh

down: ## Stop the stack, keep its data
	./scripts/dev-down.sh

reset: ## Stop the stack and delete its data
	./scripts/dev-down.sh --volumes

demo: ## Start the demo installation (sample organisations and demo users; own data, stop the development stack first)
	ZELVO_PROFILE=demo ./scripts/dev-up.sh

demo-down: ## Stop the demo installation, keep its data
	ZELVO_PROFILE=demo ./scripts/dev-down.sh

demo-wipe: ## Stop the demo installation and delete its data (the next make demo seeds it again)
	ZELVO_PROFILE=demo ./scripts/dev-down.sh --volumes

test-installation: ## Start the test installation for building integrations (own data, "test" in every API response and webhook; stop the development stack first)
	ZELVO_PROFILE=test ./scripts/dev-up.sh

test-installation-down: ## Stop the test installation, keep its data
	ZELVO_PROFILE=test ./scripts/dev-down.sh

test-installation-wipe: ## Stop the test installation and delete its data
	ZELVO_PROFILE=test ./scripts/dev-down.sh --volumes

logs: ## Follow the logs of all services
	cd deploy/compose && docker compose logs -f

test: test-api test-keycloak test-web ## Run backend, Keycloak extension and frontend tests

test-api: ## Backend unit and integration tests (needs Docker for PostgreSQL)
	dotnet test --solution Zelvo.slnx

test-keycloak: ## Keycloak extension tests (needs Java 21 and Maven)
	cd src/keycloak && mvn -B verify

test-web: ## Frontend lint, type check and component tests
	cd src/web && npm ci && npm run lint && npm run typecheck && npm test

e2e: ## End-to-end tests against the running stack (run make up first)
	cd tests/e2e && npm ci && npx playwright test

e2e-demo: ## End-to-end tests of demo mode, then the WCAG 2.2 AA audit of every page, against the running demo (run make demo first)
	cd tests/e2e && npm ci && E2E_DEMO=1 npx playwright test

e2e-visual: ## Visual-regression screenshots of every theme against a freshly started demo, in the Playwright container (run make demo first)
	./scripts/e2e-visual.sh

e2e-visual-update: ## Make new visual-regression baselines (commit them in a pull request that shows them)
	./scripts/e2e-visual.sh --update-snapshots

e2e-themes: ## The WCAG 2.2 AA audit of every page in one theme and mode: make e2e-themes THEME=enterprise MODE=dark (run make demo first)
	cd tests/e2e && npm ci && E2E_DEMO=1 E2E_THEME=$(THEME) E2E_MODE=$(MODE) npx playwright test --project demo-accessibility --no-deps
