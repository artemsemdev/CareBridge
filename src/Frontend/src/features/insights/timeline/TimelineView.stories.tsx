import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, within } from "storybook/test";
import {
  buildTimeline,
  sampleTimeline,
} from "@/features/insights/testing/timeline-fixtures";
import { TimelineView } from "@/features/insights/timeline/TimelineView";
import { ApiError } from "@/shared/api";

const loaded = {
  status: "success",
  entries: sampleTimeline,
  hasMore: false,
  loadingMore: false,
  loadMoreError: null,
  loadMore: fn(),
} as const;

const meta = {
  title: "Insights/Case timeline",
  component: TimelineView,
  args: {
    categories: [],
    onCategoriesChange: fn(),
    timeline: loaded,
    today: "2026-12-04",
    onRefresh: fn(),
    refreshing: false,
  },
} satisfies Meta<typeof TimelineView>;

export default meta;
type Story = StoryObj<typeof meta>;

/**
 * A case's week, newest first and grouped by UTC day: this morning's reading raised a critical alert, which created a
 * task and sent a notification. Each entry names its category in words, and an alert its severity, with an icon.
 */
export const Overview: Story = {
  tags: ["visual"],
  play: async ({ canvas, args, userEvent }) => {
    await expect(
      canvas
        .getAllByRole("heading", { level: 3 })
        .map((heading) => heading.textContent),
    ).toEqual([
      "Today",
      "Yesterday",
      "Wednesday, 2 December 2026",
      "Tuesday, 1 December 2026",
    ]);
    const items = canvas.getAllByRole("listitem");
    await expect(items).toHaveLength(9);
    await expect(items[2]).toHaveTextContent("AlertSeverity: Critical");
    await expect(canvas.getByRole("status")).toHaveTextContent(
      "Showing 9 events, all of them.",
    );
    const filters = canvas.getByRole("group", { name: "Filter by category" });
    await userEvent.click(
      within(filters).getByRole("button", { name: "Alerts" }),
    );
    await expect(args.onCategoriesChange).toHaveBeenCalledWith(["alert"]);
    await userEvent.click(canvas.getByRole("button", { name: "Refresh" }));
    await expect(args.onRefresh).toHaveBeenCalled();
  },
};

/** Filtered to alerts and tasks: the chosen categories are pressed, "All" is not. */
export const Filtered: Story = {
  args: {
    categories: ["alert", "task"],
    timeline: {
      ...loaded,
      entries: sampleTimeline.filter(
        (entry) => entry.category === "alert" || entry.category === "task",
      ),
    },
  },
  play: async ({ canvas }) => {
    const filters = canvas.getByRole("group", { name: "Filter by category" });
    await expect(
      within(filters).getByRole("button", { name: "All" }),
    ).toHaveAttribute("aria-pressed", "false");
    await expect(
      within(filters).getByRole("button", { name: "Tasks" }),
    ).toHaveAttribute("aria-pressed", "true");
    await expect(canvas.getAllByRole("listitem")).toHaveLength(3);
  },
};

/** More pages to come: the next loads as the end scrolls into view, or with "Load more". */
export const MorePages: Story = {
  args: {
    timeline: { ...loaded, entries: buildTimeline(25), hasMore: true },
  },
  play: async ({ canvas, args, userEvent }) => {
    await expect(canvas.getByRole("status")).toHaveTextContent(
      "Showing 25 events, more load as you scroll.",
    );
    await userEvent.click(canvas.getByRole("button", { name: "Load more" }));
    if (args.timeline.status === "success") {
      await expect(args.timeline.loadMore).toHaveBeenCalled();
    }
  },
};

/** The next page failed: the entries already loaded stay, the problem shows below them, and "Load more" retries. */
export const LoadMoreFailed: Story = {
  args: {
    timeline: {
      ...loaded,
      entries: buildTimeline(25),
      hasMore: true,
      loadMoreError: new ApiError({
        status: 503,
        title: "Service Unavailable",
      }),
    },
  },
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("alert")).toHaveTextContent("HTTP 503");
    await expect(canvas.getAllByRole("listitem")).toHaveLength(25);
  },
};

/** A case insights has no events for yet. */
export const Empty: Story = {
  args: { timeline: { ...loaded, entries: [] } },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("heading", { level: 3, name: "No events yet" }),
    ).toBeVisible();
  },
};

/** No events in the chosen categories: one click shows them all. */
export const EmptyFiltered: Story = {
  args: { categories: ["appointment"], timeline: { ...loaded, entries: [] } },
  play: async ({ canvas, args, userEvent }) => {
    await userEvent.click(
      canvas.getByRole("button", { name: "Show every category" }),
    );
    await expect(args.onCategoriesChange).toHaveBeenCalledWith([]);
  },
};

/** The first read, announced once. */
export const Loading: Story = {
  args: { timeline: { status: "pending" }, refreshing: true },
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("status")).toHaveTextContent(
      "Loading the timeline…",
    );
    await expect(
      canvas.getByRole("button", { name: "Refreshing…" }),
    ).toBeDisabled();
  },
};

/** The read failed: the problem with "Try again". */
export const Failed: Story = {
  args: {
    timeline: {
      status: "error",
      error: new ApiError({
        status: 503,
        title: "Service Unavailable",
        traceId: "4bf92f3577b34da6a3ce929d0e0e4736",
      }),
      retry: fn(),
    },
  },
  play: async ({ canvas, args, userEvent }) => {
    const problem = canvas.getByRole("alert");
    await userEvent.click(
      within(problem).getByRole("button", { name: "Try again" }),
    );
    if (args.timeline.status === "error") {
      await expect(args.timeline.retry).toHaveBeenCalled();
    }
  },
};
