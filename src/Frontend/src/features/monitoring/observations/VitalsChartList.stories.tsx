import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn } from "storybook/test";
import { VitalsChartList } from "@/features/monitoring/observations/VitalsChartList";
import {
  fixtureNow,
  hoursAgo,
  observationCatalog,
  sampleReadings,
} from "@/features/monitoring/testing/observation-fixtures";
import { FailedRequest } from "../../../../.storybook/request-states";

const meta = {
  title: "Monitoring/Vitals charts",
  component: VitalsChartList,
  args: {
    types: observationCatalog,
    observations: {
      items: [...sampleReadings],
      from: hoursAgo(7 * 24),
      to: fixtureNow,
      complete: true,
    },
    rangeLabel: "7 days",
  },
  render: (args) => (
    <div className="max-w-3xl">
      <VitalsChartList {...args} />
    </div>
  ),
} satisfies Meta<typeof VitalsChartList>;

export default meta;
type Story = StoryObj<typeof meta>;

/** The heart-failure patient's week: one chart per type with readings, in the catalog's order. */
export const HeartFailureWeek: Story = {
  play: async ({ canvas }) => {
    const titles = canvas
      .getAllByRole("figure")
      .map((figure) => figure.querySelector("h3")?.textContent);
    await expect(titles).toEqual([
      "Heart rate (/min)",
      "Systolic blood pressure (mm[Hg])",
      "Body weight (kg)",
    ]);
  },
};

/** No readings in the range: an empty state rather than empty charts. */
export const Empty: Story = {
  args: {
    observations: {
      items: [],
      from: hoursAgo(48),
      to: fixtureNow,
      complete: true,
    },
    rangeLabel: "48 hours",
  },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("heading", { name: "No readings in the last 48 hours" }),
    ).toBeVisible();
  },
};

/**
 * The readings or the observation types failed to load: the Observations tab shows the request's problem details with
 * "Try again" (which loads the failed ones again) in the charts' place.
 */
export const Error: Story = {
  render: () => (
    <div className="max-w-3xl">
      <FailedRequest onRetry={fn()} />
    </div>
  ),
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("alert")).toHaveTextContent("(HTTP 503)");
    await expect(canvas.queryAllByRole("figure")).toHaveLength(0);
    await expect(
      canvas.getByRole("button", { name: "Try again" }),
    ).toBeVisible();
  },
};

/** More readings than one load fetches: the charts say that the oldest readings are left out. */
export const Incomplete: Story = {
  args: {
    observations: {
      items: [...sampleReadings],
      from: hoursAgo(30 * 24),
      to: fixtureNow,
      complete: false,
    },
    rangeLabel: "30 days",
  },
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("status")).toHaveTextContent(
      "The charts show the latest 1,000 readings of the last 30 days.",
    );
  },
};
