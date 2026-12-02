import type { Meta, StoryObj } from "@storybook/react-vite";
import { InfoIcon, TriangleAlertIcon } from "lucide-react";
import { expect } from "storybook/test";
import { Alert, AlertDescription, AlertTitle } from "@/shared/ui/alert";

const meta = {
  title: "UI/Alert",
  component: Alert,
} satisfies Meta<typeof Alert>;

export default meta;
type Story = StoryObj<typeof meta>;

export const Variants: Story = {
  render: () => (
    <div className="flex max-w-lg flex-col gap-3">
      <Alert>
        <InfoIcon aria-hidden="true" />
        <AlertTitle>Synthetic data</AlertTitle>
        <AlertDescription>
          Every patient in CareBridge is generated. No real health data is
          stored.
        </AlertDescription>
      </Alert>
      <Alert variant="destructive">
        <TriangleAlertIcon aria-hidden="true" />
        <AlertTitle>Escalation overdue</AlertTitle>
        <AlertDescription>
          The critical alert for CB-1042 has waited 3 hours.
        </AlertDescription>
      </Alert>
    </div>
  ),
  play: async ({ canvas }) => {
    await expect(canvas.getAllByRole("alert")).toHaveLength(2);
  },
};
