import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { AppBreadcrumbs } from "@/shared/layout/AppBreadcrumbs";

const meta = {
  title: "UI/Breadcrumb",
  component: AppBreadcrumbs,
  args: {
    items: [
      { label: "Cases", href: "/cases" },
      { label: "CB-1042", href: "/cases/CB-1042" },
      { label: "Care plan" },
    ],
  },
} satisfies Meta<typeof AppBreadcrumbs>;

export default meta;
type Story = StoryObj<typeof meta>;

/** The trail ends at the current page, which is not a link. */
export const Trail: Story = {
  play: async ({ canvas }) => {
    const nav = canvas.getByRole("navigation", { name: "Breadcrumb" });
    await expect(nav).toBeVisible();
    await expect(canvas.getByRole("link", { name: "Cases" })).toHaveAttribute(
      "href",
      "/cases",
    );
    await expect(canvas.getByText("Care plan")).toHaveAttribute(
      "aria-current",
      "page",
    );
  },
};
