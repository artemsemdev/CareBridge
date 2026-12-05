import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, within } from "storybook/test";
import { TaskSlaChart } from "@/features/insights/charts/TaskSlaChart";
import { SectionState } from "@/features/insights/dashboard/SectionState";
import {
  buildTaskSla,
  busySlaActivity,
  fixtureDay,
  sampleSlaActivity,
} from "@/features/insights/testing/insights-fixtures";
import { unavailableError } from "../../../../.storybook/request-states";

const meta = {
  title: "Insights/Task SLA compliance",
  component: TaskSlaChart,
  args: {
    sla: buildTaskSla(fixtureDay(29), fixtureDay(0), sampleSlaActivity),
    rangeLabel: "30 days",
  },
  render: (args) => (
    <div className="max-w-3xl">
      <TaskSlaChart {...args} />
    </div>
  ),
} satisfies Meta<typeof TaskSlaChart>;

export default meta;
type Story = StoryObj<typeof meta>;

/** The range's compliance rate as the headline, and the tasks completed per day: on time (solid) under late (hatched). */
export const Normal: Story = {
  play: async ({ canvas }) => {
    await expect(canvas.getByText("83 %")).toBeVisible();
    await expect(
      canvas.getByRole("img", { name: "Task SLA compliance" }),
    ).toHaveAccessibleDescription(
      "83 % of the 12 tasks completed in the last 30 days met their due time: 10 on time, 2 late. Most late in a day: 2, on 3 Dec 2026.",
    );
  },
};

/** No task completed in the range: no rate (the API's `null`), and the summary says why. */
export const Empty: Story = {
  args: { sla: buildTaskSla(fixtureDay(29), fixtureDay(0)) },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByText(
        "No tasks were completed in the last 30 days, so there is no compliance rate yet.",
      ),
    ).toBeVisible();
    await expect(canvas.queryByRole("img")).not.toBeInTheDocument();
  },
};

/**
 * The SLA statistics failed to load: the dashboard's `SectionState` shows the request's problem details with
 * "Try again" in the chart's place, while the other charts stay.
 */
export const Error: Story = {
  render: (args) => (
    <div className="max-w-3xl">
      <SectionState
        section={{ status: "error", error: unavailableError, retry: fn() }}
        loadingLabel="Loading task SLA compliance…"
      >
        {() => <TaskSlaChart {...args} />}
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

/** A busy quarter: tasks completed every day, some late. */
export const Many: Story = {
  args: {
    sla: buildTaskSla(fixtureDay(89), fixtureDay(0), busySlaActivity(90)),
    rangeLabel: "90 days",
  },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("img", { name: "Task SLA compliance" }),
    ).toHaveAccessibleDescription(/completed in the last 90 days/);
  },
};

/** The table fallback: each day's tasks on time and late, and that day's share on time in words. */
export const TableFallback: Story = {
  args: {
    sla: buildTaskSla(fixtureDay(6), fixtureDay(0), sampleSlaActivity),
    rangeLabel: "7 days",
    defaultShowTable: true,
  },
  play: async ({ canvas }) => {
    const table = canvas.getByRole("table", {
      name: "Tasks completed per day (UTC), newest first",
    });
    await expect(within(table).getAllByRole("row")).toHaveLength(8);
    await expect(table).toHaveTextContent("None completed");
    await expect(table).toHaveTextContent("60 %");
  },
};
