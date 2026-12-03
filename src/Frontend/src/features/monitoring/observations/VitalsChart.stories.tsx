import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { VitalsChart } from "@/features/monitoring/observations/VitalsChart";
import {
  buildObservation,
  catalogType,
  fixtureNow,
  heartRateSeries,
  hoursAgo,
  newestFirst,
  sampleReadings,
} from "@/features/monitoring/testing/observation-fixtures";

const systolicReadings = newestFirst(
  [124, 131, 186, 148, 135, 166, 138].map((value, day) =>
    buildObservation("8480-6", value, (6 - day) * 24 + 2),
  ),
);

const meta = {
  title: "Monitoring/Vitals chart",
  component: VitalsChart,
  args: {
    type: catalogType("8867-4"),
    readings: heartRateSeries(7),
    from: hoursAgo(7 * 24),
    to: fixtureNow,
    rangeLabel: "7 days",
  },
  render: (args) => (
    <div className="max-w-3xl">
      <VitalsChart {...args} />
    </div>
  ),
} satisfies Meta<typeof VitalsChart>;

export default meta;
type Story = StoryObj<typeof meta>;

/** A normal week of heart rates: the bands above 120 and below 50 /min are shaded, and every reading is a plain dot. */
export const Normal: Story = {
  play: async ({ canvas }) => {
    const chart = canvas.getByRole("img", { name: "Heart rate (/min)" });
    await expect(chart).toHaveAccessibleDescription(/None abnormal\.$/);
    await expect(
      canvas.getByRole("list", { name: "Heart rate chart key" }),
    ).toHaveTextContent("High: above 120 /min or below 50 /min");
  },
};

/**
 * Systolic pressure with readings in the medium, high and critical bands: each band is shaded and labelled, and each
 * abnormal reading has its severity's shape (triangle, diamond, square) as well as its colour.
 */
export const WithAbnormal: Story = {
  tags: ["visual"],
  args: { type: catalogType("8480-6"), readings: systolicReadings },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("img", { name: "Systolic blood pressure (mm[Hg])" }),
    ).toHaveAccessibleDescription(
      "Latest: 138 mm[Hg] on 3 Dec 2026, 08:00 UTC. 7 readings in the last 7 days, from 124 to 186 mm[Hg]. 3 abnormal: 1 critical, 1 high, 1 medium.",
    );
    await expect(canvas.getByText("Critical > 180")).toBeInTheDocument();
  },
};

/** Body weight has no threshold bands: no shading, and the summary names the trend rule that follows it instead. */
export const WithoutBands: Story = {
  args: {
    type: catalogType("29463-7"),
    readings: sampleReadings.filter((reading) => reading.code === "29463-7"),
  },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("img", { name: "Body weight (kg)" }),
    ).toHaveAccessibleDescription(/the trend is checked: Weight gain/);
  },
};

/** A month of readings every 12 hours, three of them abnormal: the line stays readable and the marks stand out. */
export const ManyReadings: Story = {
  args: {
    readings: heartRateSeries(30, [
      [131, 200],
      [44, 410],
      [126, 610],
    ]),
    from: hoursAgo(30 * 24),
    rangeLabel: "30 days",
  },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("img", { name: "Heart rate (/min)" }),
    ).toHaveAccessibleDescription(
      /63 readings in the last 30 days, from 44 to 131 \/min\. 3 abnormal: 3 high\.$/,
    );
  },
};

/** The table fallback: "Show table" reveals every reading with its grade in words, and hides it again. */
export const TableFallback: Story = {
  args: { type: catalogType("8480-6"), readings: systolicReadings },
  play: async ({ canvas, userEvent }) => {
    const toggle = canvas.getByRole("button", {
      name: "Show table of Systolic blood pressure readings",
    });
    await userEvent.click(toggle);
    await expect(toggle).toHaveAttribute("aria-expanded", "true");
    const table = canvas.getByRole("table", {
      name: "Systolic blood pressure readings, newest first",
    });
    await expect(table).toHaveTextContent("Critical systolic blood pressure");
    await expect(table).toHaveTextContent("Elevated systolic blood pressure");
    await userEvent.click(toggle);
    await expect(canvas.queryByRole("table")).not.toBeInTheDocument();
  },
};
