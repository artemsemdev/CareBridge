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
import { FailedRequest } from "../../../.storybook/request-states";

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

/**
 * No rows: the caption and the column headers stay, so the reader still learns what the table would hold, and one cell
 * across every column says in words that there is nothing, rather than an empty body. A page whose whole list is empty
 * shows an `EmptyState` with a next step instead (States/Empty state).
 */
export const Empty: Story = {
  tags: ["visual"],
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
        <TableRow className="hover:bg-transparent">
          <TableCell
            colSpan={3}
            className="h-24 text-center whitespace-normal text-muted-foreground"
          >
            No follow-up calls this week.
          </TableCell>
        </TableRow>
      </TableBody>
    </Table>
  ),
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("table", {
        name: "Follow-up calls this week (synthetic)",
      }),
    ).toBeVisible();
    await expect(canvas.getAllByRole("columnheader")).toHaveLength(3);
    await expect(
      canvas.getByRole("cell", { name: "No follow-up calls this week." }),
    ).toBeVisible();
  },
};

/**
 * The rows failed to load: the table's place holds the request's problem details (`role="alert"`: the title, the HTTP
 * status and the trace ID) with "Try again", as every list page shows it. No empty table suggests there is no data.
 */
export const Error: Story = {
  tags: ["visual"],
  render: () => (
    <div className="max-w-xl">
      <FailedRequest />
    </div>
  ),
  // Assertions only: the visual baseline is taken after the play function, so it must leave no focus or hover behind.
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("alert")).toHaveTextContent("(HTTP 503)");
    await expect(canvas.queryByRole("table")).not.toBeInTheDocument();
    await expect(
      canvas.getByRole("button", { name: "Try again" }),
    ).toBeVisible();
  },
};
