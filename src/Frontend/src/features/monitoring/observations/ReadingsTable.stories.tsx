import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { gradeReadings } from "@/features/monitoring/components/grading";
import { ReadingsTable } from "@/features/monitoring/observations/ReadingsTable";
import {
  buildObservation,
  catalogType,
  newestFirst,
  sampleReadings,
} from "@/features/monitoring/testing/observation-fixtures";

const spo2 = catalogType("59408-5");

const meta = {
  title: "Monitoring/Readings table",
  component: ReadingsTable,
  args: {
    display: spo2.display,
    hasBands: true,
    graded: gradeReadings(
      newestFirst(
        [97, 95, 93, 96, 88, 94].map((value, index) =>
          buildObservation("59408-5", value, index * 8 + 1, {
            source: index === 2 ? "manual" : "device",
          }),
        ),
      ),
      spo2.thresholdRule,
    ),
  },
} satisfies Meta<typeof ReadingsTable>;

export default meta;
type Story = StoryObj<typeof meta>;

/**
 * A chart's text alternative: every reading with its time, value and unit, source, and grade in words. An abnormal
 * reading carries its severity's badge (colour, icon and label) and its band's title, and the chart's mark beside the
 * value.
 */
export const Graded: Story = {
  play: async ({ canvas }) => {
    const table = canvas.getByRole("table", {
      name: `${spo2.display} readings, newest first`,
    });
    const rows = canvas.getAllByRole("row");
    await expect(rows).toHaveLength(7);
    await expect(table).toHaveTextContent("CriticalCritical oxygen saturation");
    await expect(table).toHaveTextContent("HighLow oxygen saturation");
    await expect(
      canvas.getAllByRole("columnheader").map((cell) => cell.textContent),
    ).toEqual(["Taken (UTC)", "Value", "Status", "Source"]);
  },
};

/** A type without threshold bands: its readings are not graded rather than normal. */
export const NotGraded: Story = {
  args: {
    display: "Body weight",
    hasBands: false,
    graded: gradeReadings(
      sampleReadings.filter((reading) => reading.code === "29463-7"),
      null,
    ),
  },
  play: async ({ canvas }) => {
    await expect(canvas.getAllByText("Not graded")).toHaveLength(7);
  },
};
