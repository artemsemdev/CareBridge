import type { Meta, StoryObj } from "@storybook/react-vite";
import { useState } from "react";
import { expect, fn, waitFor } from "storybook/test";
import { CaseFilters } from "@/features/care-management/cases/CaseFilters";
import type { CaseListSearch } from "@/features/care-management/cases/case-list-search";

/** The filters with their own state, as the page's address would hold it. */
function StatefulFilters({
  initial,
  onSearchChange,
}: {
  initial: CaseListSearch;
  onSearchChange: (change: Partial<CaseListSearch>) => void;
}) {
  const [search, setSearch] = useState(initial);
  return (
    <CaseFilters
      search={search}
      onSearchChange={(change) => {
        onSearchChange(change);
        setSearch((previous) => ({ ...previous, ...change }));
      }}
    />
  );
}

const meta = {
  title: "Care Management/Case filters",
  component: StatefulFilters,
  args: { initial: {}, onSearchChange: fn() },
} satisfies Meta<typeof StatefulFilters>;

export default meta;
type Story = StoryObj<typeof meta>;

/** Statuses toggle on and off; "All statuses" clears them. */
export const Statuses: Story = {
  play: async ({ canvas, userEvent, args }) => {
    const group = canvas.getByRole("group", { name: "Filter by status" });
    await expect(group).toBeVisible();
    await userEvent.click(canvas.getByRole("button", { name: "On hold" }));
    await userEvent.click(canvas.getByRole("button", { name: "Active" }));
    await expect(args.onSearchChange).toHaveBeenLastCalledWith({
      status: "active,onHold",
    });
    await expect(
      canvas.getByRole("button", { name: "All statuses" }),
    ).toHaveAttribute("aria-pressed", "false");
    await userEvent.click(canvas.getByRole("button", { name: "All statuses" }));
    await expect(args.onSearchChange).toHaveBeenLastCalledWith({
      status: undefined,
    });
  },
};

/** Every filter set, as a link or a reload restores them, with "Clear filters". */
export const AllFilters: Story = {
  args: {
    initial: {
      status: "active,readmitted",
      dischargedFrom: "2026-11-01",
      dischargedTo: "2026-11-30",
      patientRef: "PT-9000",
    },
  },
  play: async ({ canvas }) => {
    await expect(canvas.getByLabelText("Patient reference")).toHaveValue(
      "PT-9000",
    );
    await expect(canvas.getByLabelText("Discharged from")).toHaveValue(
      "2026-11-01",
    );
    await expect(
      canvas.getByRole("button", { name: "Clear filters" }),
    ).toBeVisible();
  },
};

/** The search applies once typing pauses, and explains a search the API would refuse. */
export const PatientRefSearch: Story = {
  play: async ({ canvas, userEvent, args }) => {
    const search = canvas.getByLabelText("Patient reference");
    await userEvent.type(search, "Jane");
    await expect(search).toHaveAttribute("aria-invalid", "true");
    await userEvent.clear(search);
    await userEvent.type(search, "pt-9000");
    await waitFor(() =>
      expect(args.onSearchChange).toHaveBeenCalledWith({
        patientRef: "PT-9000",
      }),
    );
    await expect(search).not.toHaveAttribute("aria-invalid");
  },
};
