import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { Button } from "@/shared/ui/button";
import {
  Card,
  CardAction,
  CardContent,
  CardDescription,
  CardFooter,
  CardHeader,
  CardTitle,
} from "@/shared/ui/card";
import { SeverityBadge } from "@/shared/ui/status-badge";

const meta = {
  title: "UI/Card",
  component: Card,
} satisfies Meta<typeof Card>;

export default meta;
type Story = StoryObj<typeof meta>;

export const CaseSummary: Story = {
  tags: ["visual"],
  render: () => (
    <Card className="max-w-sm">
      <CardHeader>
        <CardTitle>CB-1042</CardTitle>
        <CardDescription>Heart failure · discharged 2 days ago</CardDescription>
        <CardAction>
          <SeverityBadge severity="high" />
        </CardAction>
      </CardHeader>
      <CardContent className="text-sm">
        Weight up 2.1 kg in 48 hours. Outreach call due today.
      </CardContent>
      <CardFooter className="gap-2">
        <Button size="sm">Open case</Button>
        <Button size="sm" variant="outline">
          Snooze
        </Button>
      </CardFooter>
    </Card>
  ),
  play: async ({ canvas }) => {
    await expect(canvas.getByText("CB-1042")).toBeVisible();
  },
};
