import { expect, test } from "@playwright/test";
import { openStory } from "./stories.ts";

// Accessibility-tree snapshots (#94, docs/accessibility.md): what a screen reader gets from each screen's main parts,
// its roles, names, states, headings, landmarks, tables and form errors (WCAG 1.3.1, 2.4.6, 3.3.1, 4.1.2), as
// Playwright's ARIA snapshot (YAML), compared with the committed one in tests/a11y/__snapshots__. A change of a name
// or a role fails the test: review it, and update with `pnpm test:a11y:update` when it is intended.
//
// The stories have fixed data and a fixed clock, so the tree is the same on every run. The tree is the page's body,
// so a dialog or a popover, which renders outside the story's root, is included.
const snapshots = [
  "shell-appshell--cora",
  "shell-appshell--ava",
  "shell-appshell--signed-out",
  "demo-persona-landing--all-personas",
  "demo-product-tour--cora-second-step",
  "care-management-case-table--caseload",
  "care-management-case-header--active",
  "care-management-case-overview--active-case",
  "care-management-care-plan--milestones",
  "care-management-case-intake-form--required-fields",
  "monitoring-alert-queue-table--mixed-severities",
  "monitoring-vitals-chart--with-abnormal",
  "monitoring-record-observation-form--client-validation",
  "coordination-work-queue-list--team-list",
  "coordination-work-queue-board--team-board",
  "coordination-work-queue-drawer--in-progress-overdue",
  "coordination-appointments-list--case-appointments",
  "notifications-notification-center-panel--mixed",
  "insights-dashboard--overview",
  "insights-case-timeline--overview",
  "audit-audit-log--auditor",
  "pages-not-found-404--unknown-address",
  "pages-forbidden-403--audit-log-for-a-care-coordinator",
  "states-problem-details--validation-problem",
];

test.use({ reducedMotion: "reduce" });

for (const id of snapshots) {
  test(`the accessibility tree of ${id}`, async ({ page }) => {
    await openStory(page, id);
    await expect(page.locator("body")).toMatchAriaSnapshot({
      name: `${id}.aria.yml`,
    });
  });
}
