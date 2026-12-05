import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, within } from "storybook/test";
import { CaseAlertsCard } from "@/features/monitoring/alerts/CaseAlertsCard";
import {
  atRealTime,
  buildAlert,
  visualSampleAlerts,
} from "@/features/monitoring/testing/alert-fixtures";
import { fixtureCaseId } from "@/features/monitoring/testing/observation-fixtures";
import { LoadingSkeleton } from "@/shared/states/LoadingSkeleton";
import { FailedRequest } from "../../../../.storybook/request-states";
import { waitForStory, withRouter } from "../../../../.storybook/router";

const meta = {
  title: "Monitoring/Case alerts panel",
  component: CaseAlertsCard,
  decorators: [withRouter(`/cases/${fixtureCaseId}?tab=observations`)],
  args: { caseId: fixtureCaseId, alerts: visualSampleAlerts },
} satisfies Meta<typeof CaseAlertsCard>;

export default meta;
type Story = StoryObj<typeof meta>;

/**
 * The case's unresolved alerts at the top of its Observations tab, most severe first, each with its severity badge,
 * when it was raised, its status when acknowledged and its escalation; then the link to the queue filtered to the case.
 * The list announces additions only (an alert a new reading raised).
 */
export const WithAlerts: Story = {
  play: async ({ canvas }) => {
    const list = canvas.getByRole("list", { name: "Alerts" });
    await expect(list).toHaveAttribute("aria-live", "polite");
    await expect(list).toHaveAttribute("aria-relevant", "additions");
    await expect(within(list).getAllByRole("listitem")).toHaveLength(6);
    await expect(
      canvas.getByRole("link", { name: "View in alert queue" }),
    ).toHaveAttribute("href", `/alerts?caseId=${fixtureCaseId}`);
  },
};

/** A new reading's alert, just raised and counting down. */
export const JustRaised: Story = {
  args: {
    alerts: atRealTime([
      buildAlert(9, {
        severity: "critical",
        raisedMinutesAgo: 0,
        title: "Critical oxygen saturation",
      }),
    ]),
  },
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("timer")).toHaveTextContent(
      /^Escalates in 1[45] min$/,
    );
  },
};

/** No open alert for the case: the card says so in words, under its heading. */
export const Empty: Story = {
  args: { alerts: [] },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByText("No open alerts for this case."),
    ).toBeVisible();
  },
};

/**
 * The alerts failed to load: the card keeps its heading and the link to the queue, and `CaseAlertsPanel` passes the
 * request's problem details with "Try again" as the placeholder in the list's place.
 */
export const Error: Story = {
  args: {
    alerts: undefined,
    placeholder: <FailedRequest onRetry={fn()} />,
  },
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(canvas.getByRole("alert")).toHaveTextContent("(HTTP 503)");
    await expect(
      canvas.queryByRole("list", { name: "Alerts" }),
    ).not.toBeInTheDocument();
    await expect(
      canvas.getByRole("button", { name: "Try again" }),
    ).toBeVisible();
  },
};

/** While the alerts load. */
export const Loading: Story = {
  args: {
    alerts: undefined,
    placeholder: (
      <LoadingSkeleton variant="list" rows={2} label="Loading alerts…" />
    ),
  },
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("status")).toHaveTextContent(
      "Loading alerts…",
    );
  },
};

/** More alerts than the panel shows: the rest are in the queue. */
export const MoreInQueue: Story = {
  args: { hasMore: true },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByText("More alerts are in the queue."),
    ).toBeVisible();
  },
};
