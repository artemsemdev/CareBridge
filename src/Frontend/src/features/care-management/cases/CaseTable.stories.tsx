import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn } from "storybook/test";
import { CaseListEmpty } from "@/features/care-management/cases/CaseListEmpty";
import { CaseTable } from "@/features/care-management/cases/CaseTable";
import { sampleCaseload } from "@/features/care-management/testing/case-fixtures";
import { FailedRequest } from "../../../../.storybook/request-states";
import { waitForStory, withRouter } from "../../../../.storybook/router";

const meta = {
  title: "Care Management/Case table",
  component: CaseTable,
  decorators: [withRouter("/cases")],
  args: { cases: [...sampleCaseload], onSortChange: fn() },
} satisfies Meta<typeof CaseTable>;

export default meta;
type Story = StoryObj<typeof meta>;

/**
 * A synthetic caseload with every case status: each status has its own badge, icon and label. The discharge date,
 * opened date and status headers sort the list; the default order is newest discharge first.
 */
export const Caseload: Story = {
  tags: ["visual"],
  play: async ({ args, canvas, userEvent }) => {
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
    await expect(
      canvas.getByRole("columnheader", { name: "Status" }),
    ).not.toHaveAttribute("aria-sort");
    // The sortable headers are buttons, reached with Tab before the rows' links.
    await userEvent.tab();
    await expect(
      canvas.getByRole("button", { name: "Discharged" }),
    ).toHaveFocus();
    await userEvent.keyboard("{Enter}");
    await expect(args.onSortChange).toHaveBeenCalledWith("dischargeDate");
    await userEvent.tab();
    await userEvent.tab();
    await userEvent.keyboard(" ");
    await expect(args.onSortChange).toHaveBeenLastCalledWith("status");
    await userEvent.tab();
    await expect(canvas.getByRole("link", { name: "PT-900001" })).toHaveFocus();
  },
};

/** Sorted by status in lifecycle order: the status header shows the direction and carries `aria-sort`. */
export const SortedByStatus: Story = {
  args: { sort: "status" },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("table", { name: "Cases by status, open first" }),
    ).toBeVisible();
    await expect(
      canvas.getByRole("columnheader", { name: "Status" }),
    ).toHaveAttribute("aria-sort", "ascending");
    await expect(
      canvas.getByRole("columnheader", { name: "Discharged" }),
    ).not.toHaveAttribute("aria-sort");
  },
};

/** While new filters or a new order load, the previous rows stay, marked busy. */
export const Busy: Story = {
  args: { busy: true },
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("table")).toHaveAttribute(
      "aria-busy",
      "true",
    );
  },
};

/**
 * No case yet: the caseload page shows `CaseListEmpty` in the table's place, which points a care coordinator to New
 * case. When filters are set it says that they match nothing and offers to clear them instead.
 */
export const Empty: Story = {
  render: () => (
    <CaseListEmpty filtered={false} canOpenCases onClearFilters={fn()} />
  ),
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(
      canvas.getByRole("heading", { name: "No cases yet" }),
    ).toBeVisible();
    await expect(
      canvas.getByText("Open the first case with New case."),
    ).toBeVisible();
    await expect(canvas.queryByRole("table")).not.toBeInTheDocument();
  },
};

/** The caseload failed to load: the page shows the request's problem details with "Try again" in the table's place. */
export const Error: Story = {
  render: () => <FailedRequest onRetry={fn()} />,
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(canvas.getByRole("alert")).toHaveTextContent(
      "Something went wrong (HTTP 503)",
    );
    await expect(
      canvas.getByRole("button", { name: "Try again" }),
    ).toBeVisible();
  },
};
