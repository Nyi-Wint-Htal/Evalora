# Evalora design system

The UI is plain HTML and CSS rendered by Razor Pages, with a little
progressive-enhancement JavaScript. There is no CSS framework on the main
screens, no chart library and no CDN. Bootstrap CSS is still loaded, but
only for the stock ASP.NET Core Identity account-management pages.

| File | Contents |
|---|---|
| `wwwroot/css/tokens.css` | Brand palette, semantic colour tokens (light and dark), type scale, spacing, radii, shadows, motion |
| `wwwroot/css/base.css` | Self-hosted fonts, element defaults, focus styles, `[hidden]`, reduced motion, utilities |
| `wwwroot/css/components.css` | Buttons, forms, cards, tables, badges, alerts, tabs, menus, dialogs, toasts, tooltips, charts |
| `wwwroot/css/layout.css` | App shell: sidebar, top bar, drawer, public header and footer |
| `wwwroot/css/pages.css` | Screen-specific layouts (dashboards, question editor, student journey, exam) |
| `wwwroot/js/app.js` | Theme, sidebar, drawer, menus, tabs, confirm dialog, toasts, copy, list filter, busy buttons |
| `wwwroot/js/question-editor.js` | Question create/edit form: format switching, dynamic rows, live preview |
| `wwwroot/js/exam.js` | Exam page: autosave, restore, timer, auto-submit, paging, navigator, submit dialog |
| `wwwroot/icons/lucide.svg` | SVG sprite of the Lucide icons in use (ISC licence), used through `<icon name="…" />` |
| `wwwroot/brand/` | Logo, symbol, wordmark, monochrome and favicon assets (SVG) |

Every screen works without JavaScript. Scripts only add behaviour on top.

## Brand

| Role | Value |
|---|---|
| Ink (text, dark surfaces) | `#252A34` |
| Primary blue | `#315DAA` |
| Accent blue | `#4779D8` |
| Soft blue (dark-theme primary) | `#8EABEA` |
| Mist (page background) | `#F2F4F8` |
| White | `#FFFFFF` |

Headings use **Plus Jakarta Sans** (700, 800) and body text uses **Inter**
(400, 500, 600). Both are self-hosted WOFF2 files under SIL OFL licences,
which are included in `wwwroot/fonts/`. The `<head>` preloads the two
fonts needed for first paint, using the same URLs as `base.css`.

## Themes

The theme is `light`, `dark` or `system`. The choice is stored in
`localStorage` (`evalora-theme`) and applied before first paint by an
inline script in `_Head.cshtml`, which avoids a flash of the wrong theme.
Every colour is used through a semantic token (`--c-text`, `--c-surface`,
`--c-primary`, …). The dark theme redefines those tokens, so components
contain no theme-specific code.

In the dark theme the primary colour becomes the soft blue `#8EABEA` with
dark text on it (7.98:1), rather than a dimmed version of the light-theme blue.

## Contrast

Ratios are computed with the WCAG 2.x relative-luminance formula. Body text
needs 4.5:1; borders, focus indicators and other non-text elements need 3:1.
Translucent backgrounds were flattened onto `--c-surface` before measuring.

#### Light theme

| Use | Tokens | Colours | Ratio | AA |
|---|---|---|---|---|
| Body text on surface | `--c-text on --c-surface` | `#252A34` / `#FFFFFF` | 14.39:1 | Pass |
| Body text on page background | `--c-text on --c-bg` | `#252A34` / `#F2F4F8` | 13.07:1 | Pass |
| Secondary text | `--c-text-2 on --c-surface` | `#4A5263` / `#FFFFFF` | 7.84:1 | Pass |
| Muted text on page background | `--c-text-muted on --c-bg` | `#5F6779` / `#F2F4F8` | 5.15:1 | Pass |
| Primary button label | `--c-on-primary on --c-primary` | `#FFFFFF` / `#315DAA` | 6.41:1 | Pass |
| Link / primary text | `--c-primary-text on --c-surface` | `#315DAA` / `#FFFFFF` | 6.41:1 | Pass |
| Success text on success background | `--c-success on --c-success-bg` | `#18703F` / `#E7F5EE` | 5.45:1 | Pass |
| Warning text on warning background | `--c-warning on --c-warning-bg` | `#8F5400` / `#FFF4E0` | 5.61:1 | Pass |
| Error text on error background | `--c-error on --c-error-bg` | `#B83227` / `#FDECEA` | 5.21:1 | Pass |
| Info text on info background | `--c-info on --c-info-bg` | `#0B6E8A` / `#E5F4F8` | 5.16:1 | Pass |
| Sidebar text | `--sidebar-text on --sidebar-bg` | `#C9CFDA` / `#252A34` | 9.20:1 | Pass |
| Sidebar section label | `--sidebar-muted on --sidebar-bg` | `#8B94A6` / `#252A34` | 4.72:1 | Pass |
| Focus ring vs surface (non-text, 3:1) | `--c-focus on --c-surface` | `#4779D8` / `#FFFFFF` | 4.20:1 | Pass |
| Form control border vs surface (non-text, 3:1) | `--c-border-input on --c-surface` | `#7D8697` / `#FFFFFF` | 3.67:1 | Pass |
| Form control border vs sunken surface (non-text, 3:1) | `--c-border-input on --c-surface-sunken` | `#7D8697` / `#F7F8FB` | 3.45:1 | Pass |

#### Dark theme

| Use | Tokens | Colours | Ratio | AA |
|---|---|---|---|---|
| Body text on surface | `--c-text on --c-surface` | `#E8ECF3` / `#1A1E26` | 14.09:1 | Pass |
| Body text on page background | `--c-text on --c-bg` | `#E8ECF3` / `#12151B` | 15.43:1 | Pass |
| Secondary text | `--c-text-2 on --c-surface` | `#B4BCCB` / `#1A1E26` | 8.74:1 | Pass |
| Muted text on surface | `--c-text-muted on --c-surface` | `#8E97A8` / `#1A1E26` | 5.68:1 | Pass |
| Primary button label | `--c-on-primary on --c-primary` | `#12151B` / `#8EABEA` | 7.98:1 | Pass |
| Link / primary text | `--c-primary-text on --c-surface` | `#8EABEA` / `#1A1E26` | 7.29:1 | Pass |
| Success text on success background | `--c-success on --c-success-bg` | `#57C98F` / `#213333` | 6.40:1 | Pass |
| Warning text on warning background | `--c-warning on --c-warning-bg` | `#F0B44C` / `#34302B` | 7.07:1 | Pass |
| Error text on error background | `--c-error on --c-error-bg` | `#F28B80` / `#342B31` | 5.72:1 | Pass |
| Info text on info background | `--c-info on --c-info-bg` | `#66C7DB` / `#23323C` | 6.75:1 | Pass |
| Sidebar text | `--sidebar-text on --sidebar-bg` | `#A9B1C1` / `#0E1116` | 8.78:1 | Pass |
| Sidebar section label | `--sidebar-muted on --sidebar-bg` | `#8B94A6` / `#0E1116` | 6.20:1 | Pass |
| Focus ring vs surface (non-text, 3:1) | `--c-focus on --c-surface` | `#8EABEA` / `#1A1E26` | 7.29:1 | Pass |
| Form control border vs surface (non-text, 3:1) | `--c-border-input on --c-surface` | `#717A8C` / `#1A1E26` | 3.87:1 | Pass |
| Form control border vs raised surface (non-text, 3:1) | `--c-border-input on --c-surface-raised` | `#717A8C` / `#222733` | 3.46:1 | Pass |

Decorative borders between cards and table rows (`--c-border`,
`--c-border-strong`) are not the only way to identify a control, so they
are intentionally softer. Text inputs, selects, textareas and the off state
of a switch use `--c-border-input`, which meets 3:1 in both themes.

## Accessibility conventions

- One `h1` per page. A skip link leads to `#main`. Landmarks are used throughout.
- Every input has a visible `<label>`. Errors come from the server-side and
  unobtrusive validation messages.
- Interactive targets are at least 24×24 px (WCAG 2.2 AA). Primary touch
  targets on student screens are 44–56 px.
- Focus is always visible (`--c-focus`, 3 px outline).
- `prefers-reduced-motion` disables animations and transitions.
- Status changes such as toasts, autosave state, timer warnings and exam
  navigation are announced through polite live regions.
- Dialogs use the native `<dialog>` element, which gives a focus trap,
  Escape to close and a backdrop.

Checked with axe-core 4.14 (WCAG 2.0/2.1/2.2 A and AA rules) on 26 page
states at widths of 375, 390, 430, 768, 1024, 1366 and 1440 px, in both
themes. No violations, no horizontal overflow, no console errors. Automated
checks don't cover everything. Keyboard and screen-reader passes are still
recommended before major releases.

## Components

| Component | Markup |
|---|---|
| Button | `ev-btn` + `ev-btn-primary` / `-secondary` / `-ghost` / `-quiet` / `-danger` / `-danger-ghost`; sizes `ev-btn-sm`, `ev-btn-lg`; `ev-btn-block` |
| Icon button | `ev-icon-btn` with an `aria-label` |
| Field | `ev-field` > `ev-label` + `ev-input` / `ev-select` / `ev-textarea` + `ev-hint` + `ev-error-text` |
| Card | `ev-card` (+ `ev-card-pad`, `ev-card-head`, `ev-card-body`, `ev-card-foot`) |
| Stat card | `ev-stat` with `ev-stat-icon`, `ev-stat-label`, `ev-stat-value`, `ev-stat-foot` |
| Table | `ev-table-wrap` > `table.ev-table`; scrolls horizontally inside its card on small screens |
| Badge / chip | `ev-badge-{success,warning,error,info,neutral,primary}`, `ev-chip` |
| Alert | `ev-alert ev-alert-{info,success,warning,error}` with an icon and `ev-alert-body` |
| Empty state | `ev-empty` with `ev-empty-art`, a heading, text and actions |
| Tabs | `ev-tabs` / `ev-tab` / `ev-tabpanel`; without JavaScript every panel is shown |
| Confirm | `<form data-confirm="…" data-confirm-title="…" data-confirm-tone="danger">` opens `#ev-confirm`; without JavaScript the form posts |
| Toast | `TempData["SuccessMessage"]` / `["ErrorMessage"]`, or `Evalora.toast(message, kind)` |
| Charts | `ev-bars`, `ev-columns`, `ev-donut`, `ev-progress`: CSS only, each with a text alternative |

## Exam page contract

`exam.js` and the integration tests depend on these hooks. Keep them when
changing the markup:

- `#assessmentForm` (with `data-save-url` and `data-attempt`), `#submitButton`,
  `#autoSubmitFlag` (`name="AutoSubmit"`), `#assessmentTimer[data-deadline]`,
  `#timerDisplay[role=timer]`, `#saveStatus`, `#resumeCode`
- Question cards: `[data-question-id][data-question-type]`, each with a hidden
  `.answer-json` field named `Answers[id]`
- Inputs: `.single-answer`, `.multi-answer`, `.single-text-answer`,
  `.matching-row[data-left] .matching-answer`, `.ordering-row[data-item] .ordering-position`
- Navigation: `[data-exam-goto]`, `[data-exam-goto-id]`, `[data-exam-prev]`,
  `[data-exam-next]`, `[data-exam-sheet]`, `#exam-confirm`,
  `#exam-confirm-submit`, `#exam-confirm-cancel`

All questions stay in one form. Paging only hides steps, so a submission
always includes every answer. Automatic submission at the deadline, or when
the server reports the attempt closed, never shows a confirmation.
