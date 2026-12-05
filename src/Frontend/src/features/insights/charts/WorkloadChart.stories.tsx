import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, within } from "storybook/test";
import { workloadRows } from "@/features/insights/charts/chart-data";
import { WorkloadChart } from "@/features/insights/charts/WorkloadChart";
import { SectionState } from "@/features/insights/dashboard/SectionState";
import {
  coraSubject,
  manyWorkloadItems,
  sampleWorkloadItems,
} from "@/features/insights/testing/insights-fixtures";
import { unavailableError } from "../../../../.storybook/request-states";

const meta = {
  title: "Insights/Workload by coordinator",
  component: WorkloadChart,
  args: { rows: workloadRows(sampleWorkloadItems, coraSubject) },
  render: (args) => (
    <div className="max-w-3xl">
      <WorkloadChart {...args} />
    </div>
  ),
} satisfies Meta<typeof WorkloadChart>;

export default meta;
type Story = StoryObj<typeof meta>;

/**
 * Cora's view: a bar per assignee, the busiest first and the unassigned work last, the overdue part hatched, and each
 * bar's numbers in words beside it. Her own row is "You"; the others are the start of a user id (no directory yet).
 */
export const Normal: Story = {
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("img", { name: "Workload by coordinator" }),
    ).toHaveAccessibleDescription(
      "14 open tasks, 4 overdue. 3 assignees; the busiest is User fd58f362…, with 5 open and 2 overdue. 3 unassigned, 1 of them overdue.",
    );
  },
};

/** Nobody has open tasks. */
export const Empty: Story = {
  args: { rows: [] },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByText("No open tasks: nobody has work waiting."),
    ).toBeVisible();
    await expect(canvas.queryByRole("img")).not.toBeInTheDocument();
  },
};

/**
 * The workload failed to load: the dashboard's `SectionState` shows the request's problem details with "Try again" in
 * the chart's place.
 */
export const Error: Story = {
  render: (args) => (
    <div className="max-w-3xl">
      <SectionState
        section={{ status: "error", error: unavailableError, retry: fn() }}
        loadingLabel="Loading the workload…"
      >
        {() => <WorkloadChart {...args} />}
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

/** Fifteen assignees: the chart shows the ten busiest and the unassigned row, the table lists everyone. */
export const Many: Story = {
  args: { rows: workloadRows(manyWorkloadItems(15), coraSubject) },
  play: async ({ canvas, userEvent }) => {
    await expect(
      canvas.getByText(
        "The chart shows the 10 busiest assignees; the table lists 5 more.",
      ),
    ).toBeVisible();
    await userEvent.click(
      canvas.getByRole("button", {
        name: "Show table of open tasks per assignee",
      }),
    );
    const table = canvas.getByRole("table", {
      name: "Open tasks per assignee, the busiest first",
    });
    await expect(within(table).getAllByRole("rowheader")).toHaveLength(16);
  },
};
