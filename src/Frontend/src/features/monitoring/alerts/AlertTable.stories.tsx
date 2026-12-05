import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, within } from "storybook/test";
import { AlertQueueEmpty } from "@/features/monitoring/alerts/AlertQueueParts";
import { AlertTable } from "@/features/monitoring/alerts/AlertTable";
import {
  alertId,
  atRealTime,
  buildAlert,
  manyAlerts,
  visualSampleAlerts,
} from "@/features/monitoring/testing/alert-fixtures";
import { FailedRequest } from "../../../../.storybook/request-states";
import { waitForStory, withRouter } from "../../../../.storybook/router";

const meta = {
  title: "Monitoring/Alert queue/Table",
  component: AlertTable,
  decorators: [withRouter("/alerts")],
  args: {
    alerts: visualSampleAlerts,
    canTriage: true,
    selected: new Set<string>(),
    onSelectedChange: fn(),
    onAcknowledge: fn(),
    onResolve: fn(),
    onAcknowledgeSelected: fn(),
    onOpenCase: fn(),
    onShowShortcuts: fn(),
    onEscalationDue: fn(),
    onReachEnd: fn(),
  },
} satisfies Meta<typeof AlertTable>;

export default meta;
type Story = StoryObj<typeof meta>;

function rows(canvasElement: HTMLElement) {
  return within(canvasElement).getAllByRole("row").slice(1);
}

/**
 * Every severity, status and escalation state, in triage order: each severity is a badge with its icon and word, an
 * escalated critical alert says so with a siren, a critical alert past its due time says "Escalation due", and an
 * acknowledged alert offers only Resolve. Each control names its alert.
 */
export const MixedSeverities: Story = {
  tags: ["visual"],
  play: async ({ canvas, canvasElement }) => {
    await expect(
      canvas.getByRole("table", { name: /^Alerts, most severe first/ }),
    ).toBeVisible();
    await expect(
      rows(canvasElement).map((row) => row.dataset.severity),
    ).toEqual(["critical", "critical", "high", "high", "medium", "low"]);
    await expect(canvas.getByText("Escalated")).toBeVisible();
    await expect(canvas.getByText("Escalation due")).toBeVisible();
    await expect(
      canvas.getAllByRole("button", { name: /^Acknowledge:/ }),
    ).toHaveLength(5);
    await expect(
      canvas.getAllByRole("button", { name: /^Resolve:/ }),
    ).toHaveLength(6);
    await expect(
      canvas.getByRole("link", {
        name: "View case: Missed milestone: follow-up call",
      }),
    ).toHaveAttribute("href", expect.stringContaining("tab=care-plan"));
  },
};

/**
 * An open critical alert counting down to its escalation: a `timer` that is never announced as it changes
 * (`aria-live="off"`), in words that change once a minute.
 */
export const CountingDown: Story = {
  args: {
    alerts: atRealTime([
      buildAlert(2, { severity: "critical", raisedMinutesAgo: 6 }),
      buildAlert(3, { severity: "high", raisedMinutesAgo: 20 }),
    ]),
  },
  play: async ({ canvas }) => {
    const timer = canvas.getByRole("timer");
    await expect(timer).toHaveAttribute("aria-live", "off");
    await expect(timer).toHaveTextContent(/^Escalates in (9|10) min$/);
  },
};

/** Two alerts selected: their rows are marked, and the header checkbox is mixed. */
export const Selected: Story = {
  args: { selected: new Set([alertId(2), alertId(3)]) },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("checkbox", { name: "Select all alerts on screen" }),
    ).toBePartiallyChecked();
    await expect(
      canvas.getByRole("checkbox", {
        name: "Select High systolic blood pressure",
      }),
    ).toBeChecked();
  },
};

/** A role that may only read the queue (the operations manager): no selection and no actions. */
export const ReadOnly: Story = {
  args: { canTriage: false },
  play: async ({ canvas }) => {
    await expect(canvas.queryByRole("checkbox")).not.toBeInTheDocument();
    await expect(
      canvas.queryByRole("button", { name: /^(Acknowledge|Resolve):/ }),
    ).not.toBeInTheDocument();
    await expect(
      canvas.getAllByRole("link", { name: /^View case/ }),
    ).toHaveLength(6);
  },
};

/**
 * A long queue by keyboard: j moves the roving focus (one row in the Tab order), x selects, a acknowledges, and j on
 * the last row asks for the next page.
 */
export const ManyByKeyboard: Story = {
  args: { alerts: manyAlerts(30) },
  play: async ({ args, canvasElement, userEvent }) => {
    const [first, second] = rows(canvasElement);
    await userEvent.keyboard("j");
    await expect(first).toHaveFocus();
    await userEvent.keyboard("j");
    await expect(second).toHaveFocus();
    await expect(
      canvasElement.querySelectorAll('tr[data-alert-id][tabindex="0"]'),
    ).toHaveLength(1);
    await userEvent.keyboard("x");
    await expect(args.onSelectedChange).toHaveBeenLastCalledWith(
      new Set([alertId(2)]),
    );
    await userEvent.keyboard("a");
    await expect(args.onAcknowledge).toHaveBeenLastCalledWith(
      expect.objectContaining({ id: alertId(2) }),
    );
    await userEvent.keyboard("{End}j");
    await expect(args.onReachEnd).toHaveBeenCalledOnce();
    await userEvent.keyboard("?");
    await expect(args.onShowShortcuts).toHaveBeenCalledOnce();
  },
};

/**
 * No alert to triage: the queue page shows `AlertQueueEmpty` in the table's place. When filters are set it says that
 * they match nothing and offers to clear them instead (Monitoring/Alert queue/Parts).
 */
export const Empty: Story = {
  render: () => <AlertQueueEmpty filtered={false} onClearFilters={fn()} />,
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(
      canvas.getByRole("heading", { name: "No alerts to triage" }),
    ).toBeVisible();
    await expect(canvas.queryByRole("table")).not.toBeInTheDocument();
  },
};

/** The queue failed to load: the page shows the request's problem details with "Try again" in the table's place. */
export const Error: Story = {
  render: () => <FailedRequest onRetry={fn()} />,
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(canvas.getByRole("alert")).toHaveTextContent("(HTTP 503)");
    await expect(
      canvas.getByRole("button", { name: "Try again" }),
    ).toBeVisible();
  },
};
