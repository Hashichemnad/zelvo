# Design system, themes and the app shell (UI redesign task U1)

Requirements UI-1 to UI-3 of [requirements.md](../requirements.md) and the plan in [ui-redesign-plan.md](../ui-redesign-plan.md). Zelvo follows the layouts and patterns of leading ITSM and CRM tools (side navigation grouped by area, a slim top bar with global search and a command palette, a Create button, breadcrumbs, consistent lists and record pages) with its own tokens, the tenant's branding and an open icon set.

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

`components/ui` (import from `@/components/ui`): `Button`, `IconButton` and `buttonClass` for links; `Card` and `SectionCard`; `PageHeader` (one `h1`, number, description, chips, actions); `Badge` (tone and words); `DataTable` (caption, column and row headers, the theme's row density, sticky header, its own sideways scrolling box); `Field` with `Input`, `Select`, `Textarea` (label, hint and error tied to the control); `EmptyState`; `Skeleton` and `SkeletonList` (a status for screen readers); `ToastProvider` and `useToast` (polite live region, assertive for failures, closable, eight seconds); `Dialog` and `ConfirmDialog` (Radix UI: focus kept and returned, the safe choice first); `Tabs` (ARIA tabs with arrow keys mirrored in Arabic). U2 to U5 move the pages onto them; until then, pages keep their own markup, which follows the theme through the same tokens.

## Libraries

Radix UI primitives `@radix-ui/react-dialog` 1.3.1 and `@radix-ui/react-dropdown-menu` 2.2.1 (MIT), `lucide-react` 1.73.0 (ISC) and `cmdk` 1.1.1 (MIT); no component framework with its own look.
