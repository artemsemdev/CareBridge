import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn } from "storybook/test";
import { gradeReading } from "@/features/monitoring/components/grading";
import { AbnormalReadingNotice } from "@/features/monitoring/record/AbnormalReadingNotice";
import {
  buildObservation,
  catalogType,
} from "@/features/monitoring/testing/observation-fixtures";

const systolic = catalogType("8480-6");
const reading = buildObservation("8480-6", 186, 0, { source: "manual" });
const grade = gradeReading(186, systolic.thresholdRule);
if (grade === null) {
  throw new Error("186 mm[Hg] is in the critical band.");
}

const meta = {
  title: "Monitoring/Abnormal reading notice",
  component: AbnormalReadingNotice,
  args: { observation: reading, grade, onDismiss: fn() },
  render: (args) => (
    <div className="max-w-sm">
      <AbnormalReadingNotice {...args} />
    </div>
  ),
} satisfies Meta<typeof AbnormalReadingNotice>;

export default meta;
type Story = StoryObj<typeof meta>;

/** After recording a reading in a band: its severity and band, in words, as a polite status. */
export const Critical: Story = {
  play: async ({ canvas, userEvent, args }) => {
    const notice = canvas.getByRole("status");
    await expect(notice).toHaveTextContent("Abnormal reading: critical");
    await expect(notice).toHaveTextContent(
      "Systolic blood pressure 186 mm[Hg] on 3 Dec 2026, 10:00 UTC is above 180 mm[Hg].",
    );
    await userEvent.click(canvas.getByRole("button", { name: "Dismiss" }));
    await expect(args.onDismiss).toHaveBeenCalledOnce();
  },
};
