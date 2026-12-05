import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, within } from "storybook/test";
import { AlertsPerDayChart } from "@/features/insights/charts/AlertsPerDayChart";
import { SectionState } from "@/features/insights/dashboard/SectionState";
import {
  buildAlertStats,
  busyAlertActivity,
  fixtureDay,
  sampleAlertActivity,
} from "@/features/insights/testing/insights-fixtures";
import { unavailableError } from "../../../../.storybook/request-states";

const meta = {
  title: "Insights/Alerts per day",
  component: AlertsPerDayChart,
  args: {
    stats: buildAlertStats(fixtureDay(29), fixtureDay(0), sampleAlertActivity),
    rangeLabel: "30 days",
  },
  render: (args) => (
    <div className="max-w-3xl">
      <AlertsPerDayChart {...args} />
    </div>
  ),
} satisfies Meta<typeof AlertsPerDayChart>;

export default meta;
type Story = StoryObj<typeof meta>;

/**
 * A month with a busy week at its end: a bar per UTC day, stacked by severity with the most severe on the axis. High
 * and low are hatched, so neighbouring segments differ in texture as well as colour; the key uses the same swatches.
 */
export const Normal: Story = {
  tags: ["visual"],
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("img", { name: "Alerts per day" }),
    ).toHaveAccessibleDescription(
      "12 alerts raised in the last 30 days: 2 critical, 4 high, 4 medium, 2 low. Busiest day: 2 Dec 2026, with 5. Over the same days, 5 acknowledged, 1 escalated and 6 resolved.",
    );
    const key = canvas.getByRole("list", { name: "Alerts per day chart key" });
    await expect(within(key).getAllByRole("listitem")).toHaveLength(4);
  },
};

/** A fresh database, or a quiet month: the summary says so, and there is no empty drawing or table. */
export const Empty: Story = {
  args: { stats: buildAlertStats(fixtureDay(29), fixtureDay(0)) },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByText("No alerts were raised in the last 30 days."),
    ).toBeVisible();
    await expect(canvas.queryByRole("img")).not.toBeInTheDocument();
    await expect(
      canvas.queryByRole("button", { name: /Show table/ }),
    ).not.toBeInTheDocument();
  },
};

/**
 * The alert statistics failed to load: the dashboard's `SectionState` shows the request's problem details with
 * "Try again" in the chart's place, while the other charts stay.
 */
export const Error: Story = {
  render: (args) => (
    <div className="max-w-3xl">
      <SectionState
        section={{ status: "error", error: unavailableError, retry: fn() }}
        loadingLabel="Loading alerts per day…"
      >
        {() => <AlertsPerDayChart {...args} />}
      </SectionState>
    </div>
  ),
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("alert")).toHaveTextContent("(HTTP 503)");
    await expect(canvas.queryByRole("img")).not.toBeInTheDocument();
    await expect(
      canvas.getByRole("button", { name: "Try again" }),
    ).toBeVisible();
  },
};

/** A busy quarter: 90 bars stay readable, with a label on every 13th day counted back from today. */
export const Many: Story = {
  args: {
    stats: buildAlertStats(
      fixtureDay(89),
      fixtureDay(0),
      busyAlertActivity(90),
    ),
    rangeLabel: "90 days",
  },
  play: async ({ canvas, canvasElement }) => {
    await expect(
      canvas.getByRole("img", { name: "Alerts per day" }),
    ).toHaveAccessibleDescription(/raised in the last 90 days/);
    await expect(canvasElement.querySelectorAll("[data-bar]")).toHaveLength(90);
  },
};

/** The table fallback: every day with its alerts by severity and that day's other changes, then the totals. */
export const TableFallback: Story = {
  args: {
    stats: buildAlertStats(fixtureDay(6), fixtureDay(0), sampleAlertActivity),
    rangeLabel: "7 days",
  },
  play: async ({ canvas, userEvent }) => {
    const toggle = canvas.getByRole("button", {
      name: "Show table of alerts per day",
    });
    await userEvent.click(toggle);
    const table = canvas.getByRole("table", {
      name: "Alerts per day (UTC), newest first",
    });
    // The header, 7 days and the totals.
    await expect(within(table).getAllByRole("row")).toHaveLength(9);
    await expect(
      within(table).getByRole("rowheader", { name: "Total" }),
    ).toBeVisible();
    await userEvent.click(toggle);
    await expect(canvas.queryByRole("table")).not.toBeInTheDocument();
  },
};
