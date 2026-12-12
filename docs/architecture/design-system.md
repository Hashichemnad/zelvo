# Design system, themes and the app shell (UI redesign tasks U1 to U6)

Requirements UI-1 to UI-4 of [requirements.md](../requirements.md) and the plan in [ui-redesign-plan.md](../ui-redesign-plan.md). Zelvo follows the layouts and patterns of leading ITSM and CRM tools (side navigation grouped by area, a slim top bar with global search and a command palette, a Create button, breadcrumbs, consistent lists and record pages) with its own tokens, the tenant's branding and an open icon set.

## Design tokens

Every colour, radius, shadow, spacing step and motion duration is a CSS variable. Tailwind reads them through `@theme` in `src/web/src/app/globals.css`, so components write `bg-surface`, `text-ink`, `text-ink-muted`, `border-line`, `bg-brand text-on-brand`, `bg-brand-soft`, `rounded-card`, `rounded-control`, `rounded-pill`, `shadow-card`, `shadow-raised`, `p-(--space-card)`, `py-(--space-row)`, `duration-(--motion-duration)`, and never a theme's own colour.

| Token | Use |
| --- | --- |
| `--color-canvas`, `--color-surface`, `--color-surface-muted`, `--color-line` | Page, cards, muted areas (table headers, inputs), borders |
| `--color-ink`, `--color-ink-muted` | Text and secondary text |
| `--color-brand`, `--color-on-brand`, `--color-brand-soft` | Links, focus, primary buttons and their text, selected rows |
| `--color-ok`, `--color-warn`, `--color-bad` | States (always with words, never colour alone) |
| `--color-nav*` | The side navigation, its current entry and its marker |
| `--radius-card`, `--radius-control`, `--radius-pill` | Shapes |
| `--shadow-card`, `--shadow-raised` | Depth of cards and of menus and dialogs |
| `--space-page`, `--space-card`, `--space-gap`, `--space-row` | Spacing and the density of table rows |
| `--motion-duration` | Transitions; 0 when the person prefers reduced motion |

The values in `globals.css` are only a fallback (Zelvo Classic, light). The single source of the themes is `src/web/src/lib/themes.ts`.

## Themes and modes

| Theme | Character | Root size | Card radius | Row padding |
| --- | --- | --- | --- | --- |
| Zelvo Classic (`classic`, default) | Today's colours in the new layout | 100 % | 0.75 rem | 0.625 rem |
| Enterprise (`enterprise`) | Calm and compact: light grey canvas, white cards, blue accents, a dark navigation, dense tables | 93.75 % | 0.25 rem | 0.375 rem |
| Modern (`modern`) | Generous spacing, soft depth, rounded cards, a pill for the current page, subtle motion | 100 % | 1.125 rem | 0.875 rem |

Each has a light and a dark palette. **Who decides:** the person's own theme and mode (Account → Language and region, or the profile menu; stored as `users.theme` and `users.colour_scheme` through `PUT /me/preferences`), else the tenant's default theme (Settings → Branding; `theme` in the published look) and the device's light or dark setting. Visitors' light or dark choice is a cookie on the device (`zelvo-mode`). The layout renders `<html data-theme="…" data-mode="light|dark|system">` and a `<style>` with the theme's tokens on the server (`themeCss`), so nothing flashes; with `system` the dark tokens sit in a `prefers-color-scheme` media query. Tailwind's `dark:` variant follows `data-mode` and, for `system`, the device.

**Brand colour.** The tenant's published brand colours (F1) are used in every theme. `brandTokens` checks the brand against the theme's surface, canvas, muted surface and its own soft tint, and the button text on it, and when any pair is under 4.5:1 it takes the nearest shade towards black (light mode) or white (dark mode) that passes. F1's publishing checks (against Zelvo Classic's surfaces) are unchanged. `themes.test.ts` checks every theme and mode with 18 sample brand colours (including yellow, pale pink, black and white) for every text pair, the navigation and its current entry, and the Enterprise navigation's marker (3:1).

## The app shell

`components/shell/AppShell.tsx` (server) works out, from the person's permissions, the license's modules and their apps, the **navigation model** of `lib/navigation.ts` (areas Home, Self-service, Service desk, Requests, Knowledge, Problems and changes, Operations, CMDB and assets, Reports and insight, Administration; the same rules the top menu had) and the **Create actions**, and renders `ShellFrame` (client):

- **Top bar** (`<header>`): Menu button (below the `lg` width; opens the navigation as a drawer, `aria-expanded`, closes after navigating), product name and logo (F1), the search box that opens the **command palette**, **Create**, notifications, the language switch and the **profile menu** (account, Settings, theme, light or dark, sign out).
- **Side navigation** (`<nav aria-label="Main">`): groups with their entries, the current page marked with `aria-current="page"` and by more than colour; collapsible to icons on wide screens (labels stay for screen readers and as tooltips; remembered on the device); a drawer (Radix Dialog) on phones and in the installed app. Logical properties only, so it is on the right in Arabic.
- **Favourites and recent pages**: kept in the browser per person (`lib/shell-storage.ts`, decision 5 of the plan); the breadcrumb bar's star (`aria-pressed`) adds or removes the current page.
- **Breadcrumbs** (`<nav aria-label="Breadcrumb">`): Home › area › section › the page's own heading; not on the home page.
- **Command palette** (Ctrl+K or ⌘K, or the search box): pages of the navigation, Create actions, favourites, recent pages and, as the person types, services, articles and their own tickets from `GET /portal/search`; cmdk (MIT) in a modal dialog; Arabic letter forms and diacritics folded when matching.

## Components

`components/ui` (import from `@/components/ui`): `Button`, `IconButton` and `buttonClass` for links; `Card` and `SectionCard`; `PageHeader` (one `h1`, number, description, chips, actions); `Badge` (tone and words); `DataTable` (caption, column and row headers, the theme's row density, sticky header, its own sideways scrolling box); `Field` with `Input`, `Select`, `Textarea` (label, hint and error tied to the control); `EmptyState`; `Skeleton` and `SkeletonList` (a status for screen readers); `ToastProvider` and `useToast` (polite live region, assertive for failures, closable, eight seconds); `Dialog` and `ConfirmDialog` (Radix UI: focus kept and returned, the safe choice first); `Tabs` (ARIA tabs with arrow keys mirrored in Arabic). U2 moved the staff lists and record pages onto them (below); U3 to U5 move the rest; until then, pages keep their own markup, which follows the theme through the same tokens.

## Lists (task U2)

Every staff list (incidents, service requests, problems, known errors, changes, custom records, customer voice, configuration items, assets, the event console) follows one pattern: `PageHeader` with the list's primary actions as buttons; `FilterPanel` (a disclosure, open by default, holding a GET form with `FilterSelect`, `FilterInput` and `FilterCheck`, the number of filters in use, Apply and Clear, and `keep` for the sort), so every filtered list has its own address and works without scripts; a count line; `DataTable`; `EmptyState`; and `Pagination` (generic: `href(page)`, arrows mirrored in Arabic). Query values are read and rebuilt with `lib/list-query.ts` (`readListQuery`, `listHref`, `activeCount`, `pick`).

`DataTable` gained:

- **Sortable headers** (`sortKey` on a column, `sort` on the table): each header is a link to the list sorted by it, ascending first, then descending; the sorted column carries `aria-sort`. Sorting is always done by the API over the whole list, never on the page shown: the ticket core's lists (incidents, service requests, problems, changes, custom records, customer voice) accept `sort` = `created`, `updated`, `number` or `title`, descending with a leading `-` (`TicketSort` in the API; incidents also `priority`, `-priority` and `due`). Lists whose API has no sort have no sort links.
- **Column choice** (`id` on the table, `label` on each column that may be hidden): the Columns menu (Radix dropdown with ticks) keeps hidden columns on the device per table (`zelvo.columns.<table>` in `lib/shell-storage.ts`; never sent anywhere). Every cell carries `data-col`, and one style rule hides a column, so tables rendered on the server need no script to be shown; the first column always shows.
- `rowTestId` and `toolbar` (count, selection) beside the column chooser.

## Record pages (task U2)

Incidents, service requests, problems, changes, custom records, customer voice records and configuration items share the record page: `RecordHeader` (back to the list, the number left to right in both languages, one `h1`, chips for state, priority, SLA and the like, actions such as the PDF or "Open in the workspace"), the work panel (state and assignment) above the tabs, `RecordTabs` and a side panel (`RecordLayout`, `SidePanel`) for the customer, configuration items and the AI assistant, below the main column on narrow screens. Tabs are Details (the default on full pages), Conversation, Related and History as the record has them, plus record-specific ones (a problem's root-cause analysis, a change's what-if, approval and tasks). The open tab is kept in the address's fragment (`#tab-history`), every tab's content stays in the page while hidden, so typed text survives, and `revealOn` opens a tab on a window event: the workspace's reply shortcuts and "Insert into reply" open the conversation. Each tab button carries `data-testid="tab-<key>"`. The incident's views are built once (`components/incidents/IncidentRecord.tsx`) for the staff page and the workspace.

## Workspace (task U2)

B4's workspace has three panes: the list (views, filters, bulk actions), the record (the record page pattern, opening on the conversation) and the context (customer, configuration items, AI assistant). The list and context panes are resized with the separators between them (WAI-ARIA window splitter: focusable, arrow keys by 16 px following the reading direction, Home and End, or a pointer drag, so dragging always has a keyboard equal, WCAG 2.5.7); widths are kept on the device. Rows use the theme's density (`--space-row`). On phones the panes stack as before.

## Home pages (task U2, UI-4)

`/` follows the person's highest role (decision 7, `lib/home.ts`): the **team lead home** (team leads and leads of a group who work on tickets), the **agent home** (holders of `incidents.read` or `requests.read`), else the portal home; a switch (`?home=lead|agent|portal`) opens the other homes the person's roles allow. The agent home has figure tiles (assigned to me, waiting in my groups' queues, at risk, breached, my approvals), my work by the soonest SLA with my service requests and tasks, SLA alerts in my groups, my groups' queues and my approvals. The team lead home has the same tiles for the groups they lead, the **team load** from F2's agent figures (last 30 days) and K4's wellbeing totals when wellbeing is on, **listed by name and never ranked** (module 21), breaches and tickets at risk, approvals waiting and the queues of the groups they lead. Every figure links to the list behind it. Administrators get the admin home first (task U4, below).

## Settings and administration (task U4)

**Where Settings are.** Every Settings section (`lib/settings-sections.ts`) belongs to one of nine **categories**: Organisation, People and access, Service desk, Catalog and forms, Channels and notifications, Operations, Experience and insight, Platform and integrations, Installation. The side navigation's **Administration** area holds the **Admin home** (administrators), **Settings** (the index) and each category the person has a section in, as a disclosure (`aria-expanded`, `aria-controls`) whose children are its sections (`settingsNavigation` in `lib/navigation.ts`; section entries have keys `settings.<key>`, so a section never takes the place of an area of the same name). A category opens by itself when the current page is one of its sections; collapsed to icons, a category links to its part of the index (`/settings#settings-<category>`). Breadcrumbs read Home › Administration › category › section › the page's own heading. The command palette lists the sections under their category and matches their description and their name in the other language. The old Settings menu (`SettingsNav`) is gone.

**The settings index** (`/settings`, `SettingsIndex`): the categories as cards with each section's name and description, and a search box (`role="search"`) that narrows them in either language with Arabic letter forms and diacritics folded, a polite status saying how many match. The setup and malware-definitions banners stay on it.

**The Settings page pattern.**

- **One heading.** The Settings layout renders the page header (`SettingsHeader`): the section's name as the page's only `h1` (id `settings-heading`, which the page's own `<section>` is labelled by) and its description. Pages no longer repeat the section's name; detail pages keep the record's name as their `h2`.
- **Lists** use the shared Settings classes (`components/settings/integrations/ui.ts`, re-exported by `components/directory/common.tsx`), which now come from the component library: buttons from `buttonClass`, controls from `controlClass`, tables with the DataTable's muted column headers, the theme's row density (`py-(--space-row)`) and row hover; shapes are the theme's (`rounded-control`, `rounded-card`).
- **Forms** that are a page's main form end in the **sticky save bar** (`SaveBar`): it stays at the bottom of the screen while the form scrolls, says "You have unsaved changes" where the form tracks them (Attachments) and offers Discard, holds Save and the outcome in a polite live region (or the form's own status line through `statusSlot`, never two live regions).
- **Problems summary** (`ProblemsSummary`, WCAG 3.3.1): a refused save (400 `validation-failed`) lists each problem from the API's `errors` at the top of the form, takes focus, and links to the field where the form knows it; the API's messages are marked `lang="en"`. Every panel that saves through `useSaver` shows it with its status line.
- **Dialogs for destructive actions.** Deleting, removing, discarding and cancelling ask in Zelvo's own dialog (`ConfirmProvider` in the layout, `useConfirm()` in components), never the browser's `confirm()`: the title is the button's own words ("Delete Finance"), the description "This cannot be undone." or the action's own warning, the safe choice first with focus, Escape cancels. Without a provider (a panel rendered alone in a component test) it answers yes.

**Admin home** (`/admin`, UI-4; for holders of `settings.manage`, `setup.manage` or `installation.manage`): tiles for the setup wizard's progress (`GET /setup`, a progress bar with its value in words), the license and modules (`GET /license`), the installation's health (`/health/ready` as on `/system-status`), the malware definitions' age (`GET /malware-definitions`: built how many days ago, against the warning period), missing translations (`GET /translations/missing`), this month's AI spending against the monthly limit (`GET /ai/usage`) and the latest audit events (`GET /audit/events`, the admin home's own audited views left out). Each tile only for the permission that reads it, each with a link to the page that handles it, every state in words as well as colour, numbers in the person's digits. It is administrators' first home on `/` (`admin` in `lib/home.ts`, before the team lead and agent homes, with U2's home switch) and stays at `/admin`, the first entry of the Administration area.

**Branding preview in the three themes.** Settings → Branding previews the draft look in tabs, one per theme (the organisation's theme marked), each in light and dark and in English and Arabic, with the theme's own canvas, surfaces, shapes and shadow and the brand colour fitted to the theme by `brandTokens`, as the app does; where the colour had to be changed to pass AA on a theme the preview says which shade is used.

## Portal and requester pages (task U3)

`components/portal/PortalLayout.tsx` holds the portal's patterns, all from the tokens:

- `PortalHero`: the search-first home's brand-tinted card with the page's one `h1`, the heading in the other language and the search (`PortalSearch`, a search icon in the box, results on a raised card).
- `PortalSection`: an `h2` with an optional "see all" link at the inline end (its chevron mirrored in Arabic).
- `LinkTile`: a card that is one link (icon in a tinted circle, title, hint); used for "Raise a ticket", popular services and the three kinds of message on Contact us.
- `WithSidePanel`: the main column and a 20 rem side panel (`<aside>`), stacked on phones; the request form has the service beside it (`ServiceSummaryCard`: fee, time to deliver, documents to have ready), a requester's ticket its facts.
- `RecordHeader` and `RecordSection`: a requester's ticket (incident, request, message, approval) as a back link and a summary card with the number, the title as `h1`, the state as a badge and actions (the PDF), then sections on cards.
- `PortalPage`: the page's rhythm (`--space-gap`); `narrow` (48 rem) for forms and reading (Report a problem, Contact us, Track, a survey, a help article).

**Catalog.** Services are cards (`ServiceTile`): the icon from `components/catalog/serviceIcons.tsx` (the catalog's icon names drawn with Lucide, instead of emoji), name as the link whose area covers the card, summary, and fee, days, sub-services and "Suspended" as badges with words. A service's page has a header card with the action, the description, documents, numbered steps, bundle parts, prerequisites and FAQ on cards, and the facts in a side panel.

**Form pattern.** The forms people fill keep their behaviour; their sections are cards (`formSection` in `components/forms/ui.ts`), the send row a muted card, and `fieldInput`, `fieldButton` and `primaryAction` use the control radius and `text-on-brand`, so every form on these classes follows the theme.

**Lists.** My tickets keeps its progress cards, with the filters on a card and an `EmptyState` when there is nothing; My requests, My incidents and My messages keep their tables inside a card (U2 moves the shared tables to `DataTable`); approvals' table gets a muted header, the theme's row density and states as badges.

**Status page and chat.** The public status page shows the overall status as a card with an icon and a coloured inline-start edge (the words carry the status), components and notices on cards with statuses as badges. The chat window has a brand header bar and message bubbles (the visitor's at the inline end on the brand tint), and the widget's own page (`/chat-widget/…`) now renders the tenant's theme, light or dark as the visitor's device is set.

**Navigation (decision 6).** Requesters' side navigation has Home, Services (request a service), Report a problem, My tickets, Contact us, My approvals and Help; My tickets also covers My incidents, My requests, My messages, My assets and My surveys (`also` in `lib/navigation.ts`), so the breadcrumb and the current entry follow there. Visitors get Home, Services, Contact us and Help. The drawer starts closed on phones and the navigation open on wide screens (U1).

`tests/e2e/specs/portal-redesign.spec.ts` (project `demo-portal`) checks the requester's and the visitor's navigation and runs axe on the home, catalog, a service, its request form, My tickets, a request, help, contact us, approvals, the status page and the open chat in each theme and mode in English and Arabic; with `E2E_SCREENSHOTS=1` it writes `docs/screenshots/u3-*`.

## The remaining pages (task U5)

Every page not covered by U2–U4 now uses the same component library and tokens. No page sets its own colours, radii or shadows any more. Every `<h1>` comes from `PageHeader`, `RecordHeader` or the portal's `PortalHero`, except two pages that are documents of their own: the account setup page and a published help article. The library gained two things:

- `PageHeader` takes `back` (`{ href, label }`): a back link above the title, with its arrow mirrored in Arabic (`data-testid="page-back"`). Pages with "Back to …" links use it instead of a link of their own.
- `SegmentNav` (with `segmentListClass` and `segmentLinkClass`) is a row of links that switches a list's view. It sits on a muted pill, the current link is raised and gets `aria-current="page"`, and the row scrolls sideways on phones. The improvement register's statuses, post-incident reviews, voice themes, problem suggestions and the assets' sections use it.

**Reports.** Each chart (`BarList`, `TrendChart`) sits on a card, with its series in token colours.
- `KpiTile` is a card with a coloured inline-start edge (`border-s-ok`, `border-s-bad`, `border-s-brand`) and `data-state`. Its note says met or missed in words, with an icon.
- `ReportShell` gives every dashboard:
  - a `PageHeader` that names who the figures cover (`report-scope`)
  - CSV, Excel, PDF and Schedule as buttons
  - the dashboards as underlined tabs, with the current one marked

**Registers and records.**
- The improvement register is a `DataTable` (column choice `improvement`) with:
  - statuses and "Overdue" as badges
  - `Pagination`
  - the themes link and New item in the header
- An improvement item and a post-incident review open on `RecordHeader`, with their facts on a card.
- Sections that held only text or a form became `SectionCard`s.
- The remaining raw tables use the shared table classes: muted header, the theme's row density and hover, inside a card that scrolls.

**Operations.**
- **Change calendar:** month navigation on a card, conflicts as warning badges, blackouts and maintenance windows on section cards, and an `EmptyState` for a month without changes.
- **Event console, status page administration, the advisory board and maintenance windows:** the same header, cards and tables.
- **Apps:** the catalog's Lucide icons in a tinted circle (no emoji), as cards whose link covers the card. An app's page has a back link, a primary "New" action and its menu as a list of links.
- **Teams tab:** a centred card with the sign-in as a primary button. Outside Teams, a note with a warning edge.
- **Payment receipt:** a printable card in both languages whose rows use the theme's density.

Components shared with U2's and U3's pages (workspace, incident panels, chats, approvals, the setup wizard, the PWA's offline page, the demo panel) also moved to:
- `rounded-control` and `rounded-card`
- `text-on-brand` on brand buttons and selected choices

`tests/e2e/specs/remaining-pages.spec.ts` (project `demo-remaining`, after `demo-portal` and `demo-admin`) runs axe on these pages:
- **As the administrator:** the reports (overview, SLA, improvement, schedules), the register and its themes, reviews and a review, the status page administration, the event console, the change calendar, the board and a meeting, apps, surveys, AI approvals, payments, privacy requests, knowledge and a new article, maintenance windows, problem suggestions and notifications.
- **As the team lead:** wellbeing, tasks, chats and customer voice.

It runs each page in each theme and mode, in English and Arabic, with 1.5 s between pages so the per-person API limit isn't reached. With `E2E_SCREENSHOTS=1` it writes `docs/screenshots/u5-*`.

## Component guide (task U6)

The short rules for each component of `components/ui`. They apply in every theme, mode and language; a page that needs something they do not cover asks for a new component rather than its own markup.

| Component | Use it for | Rules |
| --- | --- | --- |
| `PageHeader` | The top of every page | Exactly one `h1` per page, from `PageHeader`, `RecordHeader` or the portal's hero. A back link (`back`) only on pages reached from a list; its arrow follows the reading direction. At most one primary action; others as secondary buttons or in a menu |
| `RecordHeader`, `RecordTabs`, `RecordLayout` | Record pages | Number, title and state chips in the header; the work panel above the tabs; Details first on full pages; the open tab in the address's fragment (`#tab-…`); side panel content (customer, items, AI) never needed to finish a task |
| `Button`, `IconButton`, `buttonClass` | Actions and links that look like buttons | Variants primary, secondary, ghost, danger; one primary per area; `IconButton` always has a label (`aria-label`), shown as a tooltip; `buttonClass` only on links, never on `div`s; danger actions go through `ConfirmDialog` |
| `Card`, `SectionCard` | Grouping content | A `SectionCard` has a heading (the next level below the page's) and holds one topic; no cards inside cards except tiles in a grid; whole-card links cover the card through the name's link, never by wrapping the card in a link |
| `Badge` | States, priorities, outcomes | Always words, never colour alone; tones neutral, info, success, warning, danger; never a link or a button |
| `DataTable`, `ColumnChoice`, `Pagination`, `FilterPanel` | Lists | A caption (visible or for screen readers); the first column a row header; sorting by the API over the whole list (`aria-sort`), never on the page shown; columns hidden by choice, never removed; filters in a GET form so the address can be shared; numbers never wrap; wide tables scroll inside their own box |
| `SegmentNav` | Switching a list's view | Links with `aria-current`, never tabs; scrolls sideways on phones |
| `Tabs` | Switching panels inside a page | ARIA tabs, arrow keys mirrored in Arabic; panels keep their content while hidden; not for navigation between pages |
| `Field`, `Input`, `Select`, `Textarea` | Forms | Every control has a visible label; hints and errors tied with `aria-describedby`; errors in words next to the field and in `ProblemsSummary` at the top with focus |
| `SaveBar` | Settings forms | Sticky at the bottom; says "unsaved changes" in words; Discard and Save; the outcome in a polite status |
| `ProblemsSummary` | Refused saves | Lists the API's `errors`, links to fields it knows, takes focus |
| `Dialog`, `ConfirmDialog`, `useConfirm` | Questions and destructive actions | Focus kept inside and returned; the safe choice first and focused; never the browser's `confirm()` |
| `EmptyState` | Lists and panels with nothing to show | Says why and, when there is one, the next step as a link or button |
| `Skeleton`, `SkeletonList` | Loading | A status for screen readers; never longer than the content it stands for |
| `ToastProvider`, `useToast` | Outcomes of actions that do not change the page | Polite, assertive for failures, closable, eight seconds; never the only place an error is said on a form |

Tokens, not colours: components and pages use the theme's tokens (`bg-surface`, `text-muted`, `border-line`, `bg-brand`, `text-on-brand`, `rounded-control`, `rounded-card`, `shadow-card`, the row density), never fixed colours, radii or shadows, so the three themes, light and dark and the tenant's brand colour apply everywhere. Logical properties only (`ms-`, `pe-`, `start-`), checked by a test.

## Visual regression (task U6)

`tests/e2e/visual/visual.spec.ts` (Playwright project `visual`, only with `E2E_VISUAL=1`) takes screenshots against the demo installation and compares them with the baselines committed in `tests/e2e/visual/__screenshots__`:

- **Themes and modes:** Zelvo Classic, Enterprise and Modern, each light and dark, set through each person's preferences (visitors through the mode cookie); English and Arabic.
- **Pages:** the visitor's and requester's homes; the agent's, team lead's and administrator's homes; the incident list (sorted by number) and an incident; Report a problem and the catalog as forms; the settings index and one Settings page per category (Branding, Roles, Incidents, Forms, Notifications, CMDB, Customer voice, Record types, License).
- **Devices:** desktop (1280 × 800) for every page, and a phone (390 × 844) for the homes, the list, the record, the form and the shell's drawer.
- **Stable pictures:** the browser's clock fixed at 2026-12-01 10:30 Dubai time, reduced motion and the demo's seeded data in the sample government entity. The demo is seeded when it is installed and the server's clock keeps going, so before each shot the spec replaces dates and times (English and Arabic, Gregorian and Hijri, Western and Arabic-Indic digits, "2 hours ago"), `<time>` elements and anything marked `data-volatile` (the license page's fingerprint) with a fixed placeholder, so the layout never moves. The sample history (F2) is seeded back from the install day and skips weekends, so which tickets are still open, who has them and the unread count change with the weekday the demo was installed: the homes' figure tiles, the agent's own work list (one placeholder line in its place), the queue and team figures and the notification count are replaced too (found when baselines made on a Tuesday failed on a Friday). The live SLA clocks and the home page's "today" boxes are masked. Baselines hold demo data only, no personal data.
- **Threshold:** a page fails when more than 0.5 % of its pixels differ beyond Playwright's colour threshold of 0.2.

Fonts must render the same as in CI, so the run always uses Playwright's own container image (`mcr.microsoft.com/playwright:v<version>-noble`, the version of `tests/e2e/package-lock.json`), locally and in CI, through `scripts/e2e-visual.sh`:

```bash
make demo
make e2e-visual          # compare with the baselines
make e2e-visual-update   # write new baselines after an intended change
```

Compare against a **freshly installed** demo (`make demo-wipe`, then `make demo`), as CI does: the homes show the people's own work, so a demo that was used, or reset after other tests ran, has other tickets assigned and other notifications, and its homes differ from the baselines.

A change that alters the look updates the baselines in the same pull request, so the reviewer sees the new images (decision 8 of the plan). CI's `visual` job runs the comparison on every change and uploads the differences (expected, actual and diff images) as the `visual-diffs` artifact when it fails. The `wcag-themes` job runs the whole WCAG 2.2 AA audit in each theme and mode (`docs/accessibility/wcag-2.2-audit.md`).

## Libraries

Radix UI primitives `@radix-ui/react-dialog` 1.3.1 and `@radix-ui/react-dropdown-menu` 2.2.1 (MIT), `lucide-react` 1.84.0 (ISC) and `cmdk` 1.1.1 (MIT); no component framework with its own look.
