import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import {
  Table,
  TableBody,
  TableCaption,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/shared/ui/table";

const meta = {
  title: "UI/Table",
  component: Table,
} satisfies Meta<typeof Table>;

export default meta;
type Story = StoryObj<typeof meta>;

/** A data table: a caption, column headers with `scope`, rows. It scrolls sideways on narrow screens. */
export const Default: Story = {
  render: () => (
    <Table className="max-w-xl">
      <TableCaption>Follow-up calls this week (synthetic)</TableCaption>
      <TableHeader>
        <TableRow>
          <TableHead scope="col">Patient</TableHead>
          <TableHead scope="col">Due</TableHead>
          <TableHead scope="col">Owner</TableHead>
        </TableRow>
      </TableHeader>
      <TableBody>
        <TableRow>
          <TableCell>PT-900001</TableCell>
          <TableCell>Mon</TableCell>
          <TableCell>Cora</TableCell>
        </TableRow>
        <TableRow>
          <TableCell>PT-900002</TableCell>
          <TableCell>Wed</TableCell>
          <TableCell>Cora</TableCell>
        </TableRow>
      </TableBody>
    </Table>
  ),
  play: async ({ canvas }) => {
    const table = canvas.getByRole("table", {
      name: "Follow-up calls this week (synthetic)",
    });
    await expect(table).toBeVisible();
    await expect(canvas.getAllByRole("columnheader")).toHaveLength(3);
    await expect(canvas.getAllByRole("row")).toHaveLength(3);
  },
};
