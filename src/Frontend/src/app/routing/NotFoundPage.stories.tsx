import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { NotFoundPage } from "@/app/routing/NotFoundPage";
import { withRouter } from "../../../.storybook/router";

const meta = {
  title: "Pages/Not found (404)",
  component: NotFoundPage,
  decorators: [withRouter("/cases/CB-9999/care-plan/archive")],
} satisfies Meta<typeof NotFoundPage>;

export default meta;
type Story = StoryObj<typeof meta>;

/** An address no route matches: it is named, with a way back to Home. */
export const UnknownAddress: Story = {
  play: async ({ canvas }) => {
    await expect(
      await canvas.findByRole("heading", { level: 1, name: "Page not found" }),
    ).toBeVisible();
    await expect(
      canvas.getByText("/cases/CB-9999/care-plan/archive"),
    ).toBeVisible();
    await expect(
      canvas.getByRole("link", { name: "Go to Home" }),
    ).toHaveAttribute("href", "/");
  },
};
