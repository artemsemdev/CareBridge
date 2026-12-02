import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { ForbiddenPage } from "@/app/routing/ForbiddenPage";
import { withRouter } from "../../../.storybook/router";

const meta = {
  title: "Pages/Forbidden (403)",
  component: ForbiddenPage,
  decorators: [withRouter("/audit")],
  args: { screen: "Audit log" },
} satisfies Meta<typeof ForbiddenPage>;

export default meta;
type Story = StoryObj<typeof meta>;

/** What Cora sees at /audit: her role does not include the audit log (ADR-018 §4). The address stays. */
export const AuditLogForACareCoordinator: Story = {
  play: async ({ canvas }) => {
    await expect(
      await canvas.findByRole("heading", {
        level: 1,
        name: "You do not have access to this page",
      }),
    ).toBeVisible();
    await expect(canvas.getByText(/does not include Audit log/)).toBeVisible();
    await expect(
      canvas.getByRole("link", { name: "Go to Home" }),
    ).toHaveAttribute("href", "/");
  },
};
