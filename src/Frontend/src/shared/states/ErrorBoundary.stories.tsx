import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { ApiError } from "@/shared/api";
import { ErrorBoundary } from "@/shared/states/ErrorBoundary";

/** A stand-in for a backend the page depends on: down until the story brings it back. */
let caseServiceUp = false;

function CaseList() {
  if (!caseServiceUp) {
    throw new ApiError({
      status: 502,
      title: "Bad Gateway",
      traceId: "00-1f2e3d4c5b6a79881f2e3d4c5b6a7988-1a2b3c4d5e6f7a8b-01",
    });
  }
  return <p>3 open cases</p>;
}

const meta = {
  title: "States/Error boundary",
  component: ErrorBoundary,
  args: { children: <CaseList /> },
  beforeEach: () => {
    caseServiceUp = false;
  },
} satisfies Meta<typeof ErrorBoundary>;

export default meta;
type Story = StoryObj<typeof meta>;

/** A failed query (an `ApiError`) shows as problem details; "Try again" renders the content again. */
export const RecoversOnRetry: Story = {
  play: async ({ canvas, userEvent }) => {
    await expect(await canvas.findByRole("alert")).toHaveTextContent(
      "Something went wrong (HTTP 502)",
    );
    caseServiceUp = true;
    await userEvent.click(canvas.getByRole("button", { name: "Try again" }));
    await expect(await canvas.findByText("3 open cases")).toBeVisible();
  },
};
