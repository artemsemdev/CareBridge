import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, within } from "storybook/test";
import { DashboardView } from "@/features/insights/dashboard/DashboardView";
import {
  buildAlertStats,
  buildTaskSla,
  buildWorkload,
  coraSubject,
  emptyDashboard,
  fixtureDay,
  sampleAlertActivity,
  sampleDashboard,
  sampleSlaActivity,
} from "@/features/insights/testing/insights-fixtures";
import { ApiError } from "@/shared/api";
import { waitForStory, withRouter } from "../../../../.storybook/router";

const month = { from: fixtureDay(29), to: fixtureDay(0) };

const meta = {
  title: "Insights/Dashboard",
  component: DashboardView,
  decorators: [withRouter("/insights")],
  args: {
    range: "30d",
    onRangeChange: fn(),
    subject: coraSubject,
    links: { cases: true, alerts: true, tasks: true },
    dashboard: { status: "success", data: sampleDashboard },
    alertStats: {
      status: "success",
      data: buildAlertStats(month.from, month.to, sampleAlertActivity),
    },
    taskSla: {
      status: "success",
      data: buildTaskSla(month.from, month.to, sampleSlaActivity),
    },
    workload: { status: "success", data: buildWorkload() },
    onRefresh: fn(),
    refreshing: false,
    connection: "connected",
  },
} satisfies Meta<typeof DashboardView>;

export default meta;
type Story = StoryObj<typeof meta>;

/**
 * The operations manager's landing page on a busy day: the key figures as of 09:30 UTC, with the critical alert ringed,
 * the month's alerts and task SLA, and the workload by coordinator. Live: pushes refresh it.
 */
export const Overview: Story = {
  tags: ["visual"],
  play: async ({ canvas, canvasElement, args, userEvent }) => {
    await waitForStory(canvasElement);
    await expect(
      canvas.getByRole("heading", { level: 1, name: "Insights" }),
    ).toBeVisible();
    await expect(canvas.getByText(/^Updated/)).toHaveTextContent(
      "Updated 09:30:00 UTC",
    );
    await expect(canvas.getAllByRole("figure")).toHaveLength(3);
    const range = canvas.getByRole("group", { name: "Date range" });
    await userEvent.click(
      within(range).getByRole("button", { name: "7 days" }),
    );
    await expect(args.onRangeChange).toHaveBeenCalledWith("7d");
    await userEvent.click(canvas.getByRole("button", { name: "Refresh" }));
    await expect(args.onRefresh).toHaveBeenCalled();
  },
};

/** The first load: each part has its own placeholder, announced once, until its read answers. */
export const Loading: Story = {
  args: {
    dashboard: { status: "pending" },
    alertStats: { status: "pending" },
    taskSla: { status: "pending" },
    workload: { status: "pending" },
    refreshing: true,
    connection: "disconnected",
  },
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(canvas.getAllByRole("status")).toHaveLength(4);
    await expect(
      canvas.getByRole("button", { name: "Refreshing…" }),
    ).toBeVisible();
    await expect(
      canvas.getByText("Not live: the figures refresh every 30 seconds."),
    ).toBeVisible();
  },
};

/** A fresh database: zeros, and each chart says it has nothing to show yet. */
export const FreshDatabase: Story = {
  args: {
    dashboard: { status: "success", data: emptyDashboard() },
    alertStats: {
      status: "success",
      data: buildAlertStats(month.from, month.to),
    },
    taskSla: { status: "success", data: buildTaskSla(month.from, month.to) },
    workload: { status: "success", data: buildWorkload([]) },
  },
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(
      canvas.getByText("No alerts were raised in the last 30 days."),
    ).toBeVisible();
    await expect(canvas.queryAllByRole("img")).toHaveLength(0);
  },
};

/** One read failed: its part shows the problem with "Try again", the others are unaffected. */
export const PartFailed: Story = {
  args: {
    taskSla: {
      status: "error",
      error: new ApiError({
        status: 503,
        title: "Service Unavailable",
        traceId: "4bf92f3577b34da6a3ce929d0e0e4736",
      }),
      retry: fn(),
    },
    connection: "reconnecting",
  },
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    const problem = canvas.getByRole("alert");
    await expect(problem).toHaveTextContent("HTTP 503");
    await expect(
      within(problem).getByRole("button", { name: "Try again" }),
    ).toBeVisible();
    await expect(canvas.getAllByRole("figure")).toHaveLength(2);
  },
};
