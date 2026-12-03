import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { CaseTable } from "@/features/care-management/cases/CaseTable";
import { sampleCaseload } from "@/features/care-management/testing/case-fixtures";
import { withRouter } from "../../../../.storybook/router";

const meta = {
  title: "Care Management/Case table",
  component: CaseTable,
  decorators: [withRouter("/cases")],
  args: { cases: [...sampleCaseload] },
} satisfies Meta<typeof CaseTable>;

export default meta;
type Story = StoryObj<typeof meta>;

/** A synthetic caseload with every case status: each status has its own badge, icon and label. */
export const Caseload: Story = {
  tags: ["visual"],
  play: async ({ canvas, userEvent }) => {
    const table = canvas.getByRole("table", {
      name: "Cases, newest discharge first",
    });
    await expect(table).toBeVisible();
    for (const label of ["Open", "Active", "On hold", "Readmitted", "Closed"]) {
      await expect(canvas.getAllByText(label).length).toBeGreaterThan(0);
    }
    await expect(
      canvas.getByRole("columnheader", { name: "Discharged" }),
    ).toHaveAttribute("aria-sort", "descending");
    // Every row's patient reference is a link, reached with Tab.
    await userEvent.tab();
    await expect(canvas.getByRole("link", { name: "PT-900001" })).toHaveFocus();
  },
};

/** While new filters load, the previous rows stay, marked busy. */
export const Busy: Story = {
  args: { busy: true },
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("table")).toHaveAttribute(
      "aria-busy",
      "true",
    );
  },
};
