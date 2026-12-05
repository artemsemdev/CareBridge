import type { Meta, StoryObj } from "@storybook/react-vite";
import { BellOffIcon } from "lucide-react";
import { expect } from "storybook/test";
import { EmptyState } from "@/shared/states/EmptyState";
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
import { FailedRequest } from "../../../.storybook/request-states";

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

/** The header every state of the card keeps: what the card is about, whatever its content. */
function OpenAlertsHeader() {
  return (
    <CardHeader>
      <CardTitle>
        <h2>Open alerts</h2>
      </CardTitle>
      <CardDescription>CB-1042 · heart failure</CardDescription>
    </CardHeader>
  );
}

/**
 * A card with nothing to list: the header stays and an `EmptyState` (a heading one level below the card's title, and a
 * sentence) says what is missing and why, so the card never looks broken or still loading.
 */
export const Empty: Story = {
  tags: ["visual"],
  render: () => (
    <Card className="max-w-sm">
      <OpenAlertsHeader />
      <CardContent>
        <EmptyState
          icon={BellOffIcon}
          headingLevel={3}
          title="No open alerts"
          description="Alerts appear here as the monitoring rules raise them."
        />
      </CardContent>
    </Card>
  ),
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("heading", { level: 2, name: "Open alerts" }),
    ).toBeVisible();
    await expect(
      canvas.getByRole("heading", { level: 3, name: "No open alerts" }),
    ).toBeVisible();
  },
};

/**
 * The card's content failed to load: the header stays and the request's problem details (`role="alert"`) with
 * "Try again" take the content's place.
 */
export const Error: Story = {
  tags: ["visual"],
  render: () => (
    <Card className="max-w-sm">
      <OpenAlertsHeader />
      <CardContent>
        <FailedRequest />
      </CardContent>
    </Card>
  ),
  // Assertions only: the visual baseline is taken after the play function, so it must leave no focus or hover behind.
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("heading", { level: 2, name: "Open alerts" }),
    ).toBeVisible();
    await expect(canvas.getByRole("alert")).toHaveTextContent("(HTTP 503)");
    await expect(
      canvas.getByRole("button", { name: "Try again" }),
    ).toBeVisible();
  },
};
