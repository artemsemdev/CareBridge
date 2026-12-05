# Accessibility: WCAG 2.2 AA audit of the v2 SPA

**Status:** audited on 5 December 2026 against WCAG 2.2 level AA ([#94](https://github.com/artemsemdev/CareBridge/issues/94)).
**Conformance:** partial. Every criterion that can be checked by tools and scripted browsers passes and is guarded by
regression checks; the screen-reader pass with VoiceOver and NVDA is **pending manual verification** (see
[the checklist](#manual-screen-reader-checklist)). The statement is at the [end](#conformance-statement).

## Scope

The React SPA in `src/Frontend` (v2), every screen, in the light and the dark theme:

| Screen                                                                                                                    | Route                       | Who sees it in the demo                |
| ------------------------------------------------------------------------------------------------------------------------- | --------------------------- | -------------------------------------- |
| Shell: sidebar navigation, header, user menu, command palette (Ctrl+K / ⌘K), skip link                                    | every route                 | every persona                          |
| Demo: persona landing page, product tour, synthetic-data banner (#100)                                                    | `/` signed out; every route | anonymous (landing), every persona     |
| Sign-in redirect                                                                                                          | any route, signed out       | anonymous                              |
| Home                                                                                                                      | `/`                         | every persona (Omar lands on Insights) |
| Inbox (notification center)                                                                                               | `/inbox`                    | every persona                          |
| Case list and intake form                                                                                                 | `/cases`                    | Cora, Dr. Lee, Omar                    |
| Case page: overview, care plan, observations (vitals chart, recording form), alerts, tasks, appointments, timeline, audit | `/cases/$caseId?tab=…`      | Cora, Dr. Lee, Omar                    |
| Alert queue with live updates and keyboard shortcuts                                                                      | `/alerts`                   | Cora, Dr. Lee (triage), Omar (read)    |
| Work queue: list, board, task drawer                                                                                      | `/tasks`                    | Cora, Dr. Lee, Omar                    |
| Appointments                                                                                                              | `/appointments`             | Cora, Dr. Lee, Omar                    |
| Notification bell and notification center                                                                                 | header, every route         | every signed-in persona                |
| Insights dashboard (charts with tables)                                                                                   | `/insights`                 | Cora, Dr. Lee, Omar                    |
| Audit explorer with CSV export                                                                                            | `/audit`                    | Ava, Omar                              |
| Configuration (a placeholder page)                                                                                        | `/admin`                    | Omar                                   |
| 403, 404 and error pages                                                                                                  | any                         | any                                    |

Out of scope: the sign-in pages themselves, served by Keycloak locally and Entra ID in Azure (outside the SPA; see
3.3.8 below), Storybook's own interface, and the Aspire dashboard.

## Method and tools

1. **Automated rules.** axe-core 4.14, `color-contrast` included, in four places: component tests (jsdom, without
   contrast), every Storybook story in Chromium in both themes (axe's default rules, best practices included; any
   violation fails), `tests/a11y` (the `wcag2a` to `wcag22aa` tags, any violation fails) and every screen of the
   running app in the E2E suite (the same tags; a `serious` or `critical` violation fails, every other is reported).
2. **Scripted keyboard walks.** Playwright presses Tab through each screen's stories and checks at every stop that
   the focused element shows an opaque indicator of at least 1 px with 3:1 contrast (the `--ring` token, checked by
   the token test), that nothing covers it (2.4.11), and that Tab leaves the story (no trap). Dialogs, sheets, menus,
   the command palette and the notification popover are opened from the keyboard, closed with Escape, and must give
   the focus back to their opener.
3. **Reflow.** Every story at 320 × 640 CSS px (1280 px at 400 % zoom) and at 640 px (200 %): no horizontal
   scrolling of the page, and axe again at that width; the E2E suite does the same on every screen with real data.
4. **Motion.** The same components with `prefers-reduced-motion: reduce` and without it: with it, animations and
   transitions last at most 0.01 ms.
5. **Accessibility tree review.** Playwright ARIA snapshots (roles, names, states, levels) of 22 stories that make up
   the screens, reviewed by hand and committed as the reference, so a change of a name or role fails a test.
6. **Contrast of tokens.** `src/shared/theme/tokens.test.ts` computes the WCAG contrast of every text and non-text
   token pair in both themes (4.5:1 text, 3:1 large text, focus ring, input borders and chart marks).
7. **Text spacing (1.4.12).** The criterion's style (line height 1.5, paragraph spacing 2em, letter spacing 0.12em,
   word spacing 0.16em) applied to the visual stories in Chromium; reviewed by hand for clipped or overlapping text.
8. **Manual review** of the criteria that tools cannot decide (meaningful sequence, sensory characteristics, consistent
   navigation and identification, labels and instructions, error suggestions), using the stories and the running
   app. The screen-reader pass is the remaining manual step.

| Tool                                  | Version | Where                                                                    |
| ------------------------------------- | ------- | ------------------------------------------------------------------------ |
| axe-core                              | 4.14.1  | `src/test/axe.ts`, Storybook `addon-a11y`, `tests/a11y`, `tests/e2e`     |
| Storybook + `@storybook/addon-vitest` | 10      | `pnpm test:storybook` (stories in Chromium, light and dark)              |
| Playwright                            | 1.65.1  | `tests/a11y` (against the static Storybook), `tests/e2e` (the whole app) |
| Vitest + Testing Library              | 5       | `pnpm test` (component tests, route titles)                              |

## Regression checks

| Check                                                                                                                                                   | File                                                  | Runs in                                             |
| ------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------- | --------------------------------------------------- |
| axe on every story, light and dark, contrast included                                                                                                   | `.storybook/preview.tsx` (`a11y.test: "error"`)       | `web` job: `pnpm test:storybook` (every PR)         |
| axe in component tests                                                                                                                                  | `src/test/axe.ts` and the feature tests               | `web` job: `pnpm test:coverage`                     |
| Contrast of every token pair, focus ring and input borders at 3:1                                                                                       | `src/shared/theme/tokens.test.ts`                     | `web` job                                           |
| Page title per route and the announcement of a navigation (2.4.2, 4.1.3)                                                                                | `src/app/routing/page-title.test.tsx`                 | `web` job                                           |
| Single-key shortcuts can be turned off (2.1.4)                                                                                                          | `src/features/monitoring/alerts/AlertTriage.test.tsx` | `web` job                                           |
| Reflow at 320 and 640 px, and axe at 320 px, for every story (1.4.10)                                                                                   | `tests/a11y/reflow.spec.ts`                           | `web-visual` job: "Accessibility checks" (every PR) |
| Focus visible, not obscured, no trap; skip link; Tab order; dialogs, menus, palette, popover, toasts (2.1.1, 2.1.2, 2.4.1, 2.4.3, 2.4.7, 2.4.11, 4.1.3) | `tests/a11y/keyboard.spec.ts`                         | `web-visual` job                                    |
| Reduced motion (2.3.3, the issue's requirement)                                                                                                         | `tests/a11y/motion.spec.ts`                           | `web-visual` job                                    |
| Accessibility tree of 22 stories (1.3.1, 2.4.6, 4.1.2)                                                                                                  | `tests/a11y/aria-snapshots.spec.ts`, `__snapshots__`  | `web-visual` job                                    |
| Every screen and case tab with real data: axe, reflow at 320 and 640 px, title, skip link, announcement                                                 | `tests/e2e/tests/shell/accessibility.spec.ts`         | `e2e-full.yml` (manual dispatch) and locally        |
| axe on every screen each persona visits                                                                                                                 | `tests/e2e` (`axe` fixture, `shell.expectScreen`)     | `e2e-full.yml`, `@smoke` subset on PRs              |

`tests/a11y` needs no AppHost: it serves `storybook-static/` and runs in the same Playwright container as the visual
tests (`pnpm test:a11y`, or `node scripts/visual-tests.ts --project=a11y` as CI does). See
[`src/Frontend/README.md`](../src/Frontend/README.md#accessibility-checks).

## Findings and fixes

Severity follows axe's impact scale: critical (blocks a task), serious, moderate, minor.

| #   | Criterion                         | Screen                                                                    | Finding                                                                                                                                                                               | Severity | Status   | Fix                                                                                                                                                                   |
| --- | --------------------------------- | ------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------- | -------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 1   | 2.4.7, 1.4.11                     | All: buttons, fields, selects, tabs, badges, links                        | The focus ring was `--ring` at 50 % opacity (shadcn/ui's default): about 1.9:1 against the background in the light theme, under the 3:1 a focus indicator needs.                      | Serious  | Fixed    | Opaque `ring-ring` in `button`, `input`, `textarea`, `native-select`, `tabs`, `badge`, `input-group` and the global outline; token test asserts 3:1 on every surface. |
| 2   | 2.4.7, 1.4.11                     | Forms: intake, record observation, task, appointment                      | A focused invalid field showed `--destructive` at 20 % (40 % dark): nearly invisible.                                                                                                 | Serious  | Fixed    | `aria-invalid:focus-visible:ring-destructive` (opaque) in the field components.                                                                                       |
| 3   | 2.4.7                             | Forms with dates and times                                                | Chrome does not match `:focus-visible` on the date input's calendar-button stop, so that Tab stop had no indicator.                                                                   | Moderate | Fixed    | `input.tsx`: date and time inputs show the ring on `:focus`.                                                                                                          |
| 4   | 2.4.7, 1.4.11                     | User menu, row action menus                                               | Menu items showed the focus only as a faint background tint.                                                                                                                          | Moderate | Fixed    | `dropdown-menu.tsx`: an inset ring on the focused item.                                                                                                               |
| 5   | 2.4.7, 1.4.11                     | Command palette                                                           | The chosen option was marked by a faint background tint only.                                                                                                                         | Moderate | Fixed    | `command.tsx`: an inset ring on the selected item.                                                                                                                    |
| 6   | 2.4.3                             | Command palette, "Put on hold" and other dialogs opened by a plain button | Closing a dialog that has no `DialogTrigger` sent the focus to the page's start, so keyboard users lost their place.                                                                  | Serious  | Fixed    | `shared/ui/return-focus.ts`: dialogs and sheets give the focus back to the element that had it when they opened.                                                      |
| 7   | 2.4.2                             | All                                                                       | Every route had the same title, "CareBridge".                                                                                                                                         | Serious  | Fixed    | `app/routing/page-title.ts`: "Case · Cases · CareBridge" from the breadcrumbs; "Page not found", "Access denied", "Signing in", "Something went wrong".               |
| 8   | 4.1.3                             | All                                                                       | A client-side navigation was silent for screen readers: no page load, nothing announced.                                                                                              | Moderate | Fixed    | `RouteAnnouncer`: the new title in a polite live region on each navigation (not the first page).                                                                      |
| 9   | 2.4.11                            | Long screens (case list, audit log, alert queue)                          | With Shift+Tab, a focused element could scroll under the sticky header.                                                                                                               | Moderate | Fixed    | `html { scroll-padding-top: header height + 0.5rem }`.                                                                                                                |
| 10  | 2.3.3 (AAA; in the issue's scope) | All                                                                       | Dialog fade and zoom, sheet slide, skeleton pulse and sidebar transitions ignored `prefers-reduced-motion`.                                                                           | Moderate | Fixed    | `index.css`: a global reduced-motion rule (animations and transitions at 0.01 ms).                                                                                    |
| 11  | 2.1.1                             | Case list, alert queue, audit log, appointments at narrow widths          | A table that scrolls sideways could not be scrolled from the keyboard (axe `scrollable-region-focusable`).                                                                            | Serious  | Fixed    | `table.tsx`: a table that overflows becomes a focusable, named region ("Alerts … (scrolls sideways)").                                                                |
| 12  | 1.4.10                            | Error and notice alerts                                                   | Long words (ids, addresses) in an `Alert` overflowed at 320 px.                                                                                                                       | Moderate | Fixed    | `alert.tsx`: `wrap-anywhere` and a shrinkable text column.                                                                                                            |
| 13  | 1.4.10                            | Appointments                                                              | The "needs attention" badge did not wrap and overflowed at 320 px.                                                                                                                    | Minor    | Fixed    | The badge wraps.                                                                                                                                                      |
| 14  | 1.3.1                             | All                                                                       | The command palette's title and description stayed in the page while it was closed: an extra "Command palette" heading for screen readers.                                            | Moderate | Fixed    | `command.tsx`: the title and description render inside the dialog.                                                                                                    |
| 15  | 4.1.2                             | All (breadcrumb)                                                          | The current page in the breadcrumb was exposed as a disabled link.                                                                                                                    | Minor    | Fixed    | `breadcrumb.tsx`: plain text with `aria-current="page"`.                                                                                                              |
| 16  | 4.1.2                             | Shell                                                                     | The sidebar's rail repeated "Toggle Sidebar" as a second button in the accessibility tree.                                                                                            | Minor    | Fixed    | `sidebar.tsx`: the rail is hidden from assistive technology; the header's toggle is the control.                                                                      |
| 17  | 2.1.4                             | Alert queue                                                               | Single-character shortcuts (`j`, `k`, `?`, Shift+A) worked page-wide and could not be turned off.                                                                                     | Serious  | Fixed    | The shortcuts dialog has a "Single-key shortcuts" option, kept between visits; arrows, Home, End, Enter and Escape stay on.                                           |
| 18  | 1.4.10                            | Notification center and design tokens stories                             | The notification story's fixed 384 px wrapper, and the token sheet's five-column grid ("Success" by 1 px with Linux font metrics), overflowed at 320 px (the app's popover was fine). | Minor    | Fixed    | The story's wrapper is `max-w-full`; the token grids have two columns below 640 px.                                                                                   |
| 19  | 1.3.1 (best practice)             | Shell                                                                     | The sidebar's brand and footer sit outside a landmark.                                                                                                                                | Minor    | Accepted | They are repeated on every page and carry no content; the navigation itself is the `Main` navigation landmark. axe's `region` rule is a best practice.                |
| 20  | 2.5.8                             | Alert queue, work queue (checkboxes)                                      | Row checkboxes are 16 × 16 px.                                                                                                                                                        | Minor    | Accepted | The spacing exception: a 24 px circle around each does not intersect another target (axe `target-size` passes).                                                       |
| 21  | 2.5.8                             | Shell                                                                     | The sidebar's rail is 16 px wide.                                                                                                                                                     | Minor    | Accepted | The equivalent exception: the header's "Toggle Sidebar" button (32 px) does the same.                                                                                 |
| 22  | 2.4.3                             | Case header status actions                                                | After a status change succeeds, the button that opened the dialog is replaced, so the focus goes to the page's start.                                                                 | Minor    | Accepted | Known limitation, below.                                                                                                                                              |

No critical finding. After the fixes axe reports no violation on any story, in either theme, at full width or at 320 px.

## Results per criterion

WCAG 2.2 level A and AA. "Automated" means a regression check covers it; "reviewed" means checked by hand in this
audit. 4.1.1 Parsing is obsolete in WCAG 2.2 and not listed.

| Criterion                                       | Result                         | Evidence                                                                                                                                        |
| ----------------------------------------------- | ------------------------------ | ----------------------------------------------------------------------------------------------------------------------------------------------- |
| 1.1.1 Non-text content                          | Supports (automated, reviewed) | Icon-only buttons are named (axe `button-name`); decorative icons are `aria-hidden`; every chart has a text summary and its numbers as a table. |
| 1.2.1–1.2.5 Time-based media                    | Not applicable                 | No audio or video.                                                                                                                              |
| 1.3.1 Info and relationships                    | Supports (automated, reviewed) | Headings, landmarks, table captions and header scopes, labelled fields, description lists; ARIA snapshots. Findings 14, 19.                     |
| 1.3.2 Meaningful sequence                       | Supports (automated)           | DOM order is the reading order; the shell's Tab order test.                                                                                     |
| 1.3.3 Sensory characteristics                   | Supports (reviewed)            | No instruction relies on shape, position or sound.                                                                                              |
| 1.3.4 Orientation                               | Supports (automated)           | No orientation lock; reflow at 320 × 640 (portrait) and 640 px.                                                                                 |
| 1.3.5 Identify input purpose                    | Not applicable                 | The SPA collects no data about its user; sign-in is outside the SPA.                                                                            |
| 1.4.1 Use of color                              | Supports (reviewed)            | Severity and status badges carry text; abnormal readings have a shape per severity; invalid fields have a message and `aria-invalid`.           |
| 1.4.2 Audio control                             | Not applicable                 | No audio.                                                                                                                                       |
| 1.4.3 Contrast (minimum)                        | Supports (automated)           | Token test and axe `color-contrast` on every story in both themes.                                                                              |
| 1.4.4 Resize text                               | Supports (automated)           | Text in `rem`; reflow at 640 px (200 %) without loss.                                                                                           |
| 1.4.5 Images of text                            | Supports (reviewed)            | None; the logo is text.                                                                                                                         |
| 1.4.10 Reflow                                   | Supports (automated)           | No page-level horizontal scroll at 320 px on any story or screen; wide tables scroll inside a focusable region (the exception for data tables). |
| 1.4.11 Non-text contrast                        | Supports (automated)           | Focus ring, input borders and chart marks at 3:1 or more (token test). Findings 1, 2, 4, 5.                                                     |
| 1.4.12 Text spacing                             | Supports (reviewed)            | No clipped or overlapping text with the text-spacing style on the visual stories.                                                               |
| 1.4.13 Content on hover or focus                | Supports (reviewed)            | Tooltips (Radix) open on hover and focus, can be dismissed with Escape, stay while hovered.                                                     |
| 2.1.1 Keyboard                                  | Supports (automated)           | Keyboard walks of every screen; alert triage, task board and command palette work without a mouse. Finding 11.                                  |
| 2.1.2 No keyboard trap                          | Supports (automated)           | Tab leaves every story; dialogs trap by design and close on Escape.                                                                             |
| 2.1.4 Character key shortcuts                   | Supports (automated)           | The alert queue's single-key shortcuts can be turned off. Finding 17.                                                                           |
| 2.2.1 Timing adjustable                         | Supports (reviewed)            | No time limit in the SPA; the session lifetime belongs to the BFF and the identity provider.                                                    |
| 2.2.2 Pause, stop, hide                         | Supports (reviewed)            | Live updates change data in place; nothing moves, scrolls or blinks (skeletons stop pulsing with reduced motion).                               |
| 2.3.1 Three flashes                             | Supports (reviewed)            | Nothing flashes.                                                                                                                                |
| 2.4.1 Bypass blocks                             | Supports (automated)           | "Skip to content" is the first Tab stop and moves the focus to `main`.                                                                          |
| 2.4.2 Page titled                               | Supports (automated)           | A title per route. Finding 7.                                                                                                                   |
| 2.4.3 Focus order                               | Supports (automated)           | Tab order test; focus returns from dialogs, sheets, menus and the palette. Findings 6, 22.                                                      |
| 2.4.4 Link purpose (in context)                 | Supports (reviewed)            | Link texts name their destination (a patient, a screen); no "click here" or "more".                                                             |
| 2.4.5 Multiple ways                             | Supports (reviewed)            | Sidebar navigation, the command palette and breadcrumbs.                                                                                        |
| 2.4.6 Headings and labels                       | Supports (automated, reviewed) | One `h1` per screen naming it; ARIA snapshots.                                                                                                  |
| 2.4.7 Focus visible                             | Supports (automated)           | An opaque indicator at every Tab stop in both themes. Findings 1–5.                                                                             |
| 2.4.11 Focus not obscured (minimum) (new)       | Supports (automated)           | The keyboard spec checks that no focused element is covered, including under the sticky header. Finding 9.                                      |
| 2.5.1 Pointer gestures                          | Supports (reviewed)            | No multipoint or path gesture.                                                                                                                  |
| 2.5.2 Pointer cancellation                      | Supports (reviewed)            | Native buttons and Radix controls act on the up event.                                                                                          |
| 2.5.3 Label in name                             | Supports (automated)           | Visible labels start the accessible names (axe `label-content-name-mismatch`, ARIA snapshots).                                                  |
| 2.5.4 Motion actuation                          | Not applicable                 | No motion input.                                                                                                                                |
| 2.5.7 Dragging movements (new)                  | Not applicable                 | No drag and drop: the task board moves tasks with buttons and a menu.                                                                           |
| 2.5.8 Target size (minimum) (new)               | Supports (automated)           | axe `target-size`; 16 px checkboxes meet the spacing exception. Findings 20, 21.                                                                |
| 3.1.1 Language of page                          | Supports (automated)           | `<html lang="en">`.                                                                                                                             |
| 3.1.2 Language of parts                         | Supports (reviewed)            | All content is English.                                                                                                                         |
| 3.2.1 On focus                                  | Supports (reviewed)            | Focus changes nothing.                                                                                                                          |
| 3.2.2 On input                                  | Supports (reviewed)            | Filters update the list in place and the address; no unexpected change of context.                                                              |
| 3.2.3 Consistent navigation                     | Supports (reviewed)            | One shell with the same order on every screen.                                                                                                  |
| 3.2.4 Consistent identification                 | Supports (reviewed)            | Same names for the same functions throughout (shared components).                                                                               |
| 3.2.6 Consistent help (new)                     | Not applicable                 | The SPA offers no help mechanism (contact, chat, help page) to repeat.                                                                          |
| 3.3.1 Error identification                      | Supports (automated)           | Field errors in text, tied by `aria-describedby`, `aria-invalid`; server errors as problem details; ARIA snapshots of the forms.                |
| 3.3.2 Labels or instructions                    | Supports (reviewed)            | Every field has a visible label, and a hint where the format matters.                                                                           |
| 3.3.3 Error suggestion                          | Supports (reviewed)            | Validation messages say what is expected, not only that the value is wrong.                                                                     |
| 3.3.4 Error prevention (legal, financial, data) | Supports (reviewed)            | Status changes with consequences confirm in a dialog; resolving an alert needs a note.                                                          |
| 3.3.7 Redundant entry (new)                     | Not applicable                 | No multi-step process asks for the same data twice.                                                                                             |
| 3.3.8 Accessible authentication (minimum) (new) | Pending manual verification    | Sign-in is Keycloak or Entra ID, outside the SPA: check that paste and password managers work and no cognitive test is asked.                   |
| 4.1.2 Name, role, value                         | Supports (automated, reviewed) | axe ARIA rules; ARIA snapshots. Findings 15, 16.                                                                                                |
| 4.1.3 Status messages                           | Supports (automated)           | Toasts in a polite live region, the route announcer, the alert queue's SLA announcement, `aria-busy` while loading. Finding 8.                  |

## Results per screen

Every screen passes axe in both themes and reflows at 320 px in its stories; the E2E suite repeats axe and the reflow
check on every screen with real data (`e2e-full.yml`).

| Screen                       | Keyboard                                                                                                                       | Notes                                                                                                       |
| ---------------------------- | ------------------------------------------------------------------------------------------------------------------------------ | ----------------------------------------------------------------------------------------------------------- |
| Shell                        | Skip link first; navigation, then header; Ctrl+K palette                                                                       | Findings 1, 6, 7, 8, 9, 14, 15, 16, 19, 21                                                                  |
| Demo (#100)                  | Landing: one button per persona card. Tour: focus on Next, arrow keys between steps, Escape ends it, the user menu restarts it | Non-modal tour dialog named by the step's title, its text as the description; the banner is a named region  |
| Sign-in redirect             | Nothing to operate                                                                                                             | Titled "Signing in"                                                                                         |
| Case list and intake form    | Filters, table, form                                                                                                           | Findings 2, 3, 11                                                                                           |
| Case page tabs               | Tabs with arrow keys; each panel                                                                                               | Care plan, observations (chart with table), alerts, tasks, appointments, timeline, audit (Omar); finding 22 |
| Alert queue (live updates)   | Roving focus on rows, shortcuts listed by `?`                                                                                  | Findings 11, 17, 20; SLA crossing announced politely once                                                   |
| Work queue                   | List, board (buttons, no drag), drawer                                                                                         | Findings 6, 20                                                                                              |
| Appointments                 | Table and propose form                                                                                                         | Findings 3, 11, 13                                                                                          |
| Notification bell and center | Popover from the keyboard, Escape closes                                                                                       | The unread count is part of the bell's name; finding 18                                                     |
| Insights dashboard           | Range selector, "Show table" per chart                                                                                         | Each chart: summary as its description, the numbers as a table                                              |
| Audit explorer               | Filters, table, record sheet, CSV export                                                                                       | Finding 11                                                                                                  |
| 403, 404, error pages        | Links back                                                                                                                     | Titled after the error                                                                                      |

## Known limitations

- **Screen-reader pass pending.** The accessibility tree is reviewed and snapshot-tested, but the announcements of
  VoiceOver and NVDA have not been heard; the checklist below is open.
- **Focus after a status change (finding 22).** When a case status action succeeds, its button is replaced by the next
  status's buttons, so the focus returns to the start of the page; the toast announces the result. Moving the focus
  to the new status would be better.
- **Sign-in (3.3.8).** Keycloak's and Entra ID's pages are not part of this audit.
- **Windows High Contrast / forced colors** has not been checked; the focus ring uses `box-shadow`, which forced
  colors mode removes, though the outline of native controls remains.
- **Automated contrast** does not see text over gradients or images; the SPA has none.

## Manual screen-reader checklist

Status of every item: **pending manual verification**. Run with VoiceOver on macOS (Safari) and NVDA on Windows
(Firefox or Chrome), signed in through the stack (`aspire run`) as Cora, Omar and Ava.

| #   | Check                                                                                                                                                                 | VoiceOver | NVDA    |
| --- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------- | --------- | ------- |
| 1   | The page title is read on load, and a navigation announces the new title once (route announcer).                                                                      | Pending   | Pending |
| 2   | Landmarks list: banner, the Main navigation, main, and the breadcrumb navigation; headings list one `h1`.                                                             | Pending   | Pending |
| 3   | The skip link is announced first and moves the reading position to the main content.                                                                                  | Pending   | Pending |
| 4   | Case list: the table is announced with its caption, column headers are read with each cell, the sort order (`aria-sort`) is read.                                     | Pending   | Pending |
| 5   | Case tabs: tab role, selected state and position ("2 of 6") are read; the panel follows.                                                                              | Pending   | Pending |
| 6   | Intake and observation forms: labels, hints and each error message are read when the field is focused; a server error is read when it appears.                        | Pending   | Pending |
| 7   | Alert queue: a row reads severity, patient and status; a live update does not interrupt; the SLA crossing is announced once; the single-key option is understandable. | Pending   | Pending |
| 8   | Toasts after an action are announced without moving the focus.                                                                                                        | Pending   | Pending |
| 9   | Notification bell: its name includes the unread count ("Notifications, 3 unread"); a new notification's toast is announced.                                           | Pending   | Pending |
| 10  | Dialogs and sheets: title and description read on open; focus returns to the opener on close.                                                                         | Pending   | Pending |
| 11  | Command palette: the combobox and the active option are read as the arrow keys move.                                                                                  | Pending   | Pending |
| 12  | Insights: each chart's summary is read as its description; "Show table" reveals a readable table.                                                                     | Pending   | Pending |
| 13  | Vitals chart: abnormal readings are announced in the table with their severity.                                                                                       | Pending   | Pending |
| 14  | Audit explorer: filters, results count, the record sheet and the CSV export button are read.                                                                          | Pending   | Pending |
| 15  | 403 and 404: the heading and the way back are read.                                                                                                                   | Pending   | Pending |
| 16  | Sign-in (3.3.8): paste and the password manager work on the Keycloak page; no cognitive test.                                                                         | Pending   | Pending |
| 17  | 200 % browser zoom and macOS "Larger text": no lost content (complements the automated reflow).                                                                       | Pending   | Pending |
| 18  | Windows High Contrast (forced colors): focus and selection remain visible.                                                                                            | n/a       | Pending |

Record the date, the browser and screen-reader versions, and any issue (as a GitHub issue linked here) when a row is
checked.

## Conformance statement

On 5 December 2026 the CareBridge v2 SPA (`src/Frontend`) **partially conforms** to WCAG 2.2 level AA. All level A and
AA criteria that can be verified by automated tools and scripted browsers (axe-core, Playwright keyboard, reflow,
motion and accessibility-tree checks, contrast computation) are met in the light and the dark theme, and 22 findings
are fixed or accepted with a documented exception. Conformance becomes full once the
[manual screen-reader checklist](#manual-screen-reader-checklist) passes, including 3.3.8 on the identity provider's
sign-in page. The audit covers the SPA only; the identity provider's pages are third-party content.

Automated checks run on every pull request (`web` and `web-visual` jobs) and in the full E2E suite (`e2e-full.yml`).
