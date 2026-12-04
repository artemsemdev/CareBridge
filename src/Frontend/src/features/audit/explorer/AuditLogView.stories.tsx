import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, within } from "storybook/test";
import { AuditLogView } from "@/features/audit/explorer/AuditLogView";
import {
  auditCaseId,
  brokenChain,
  buildAuditRecords,
  intactChain,
  sampleAuditRecords,
  summaryOf,
} from "@/features/audit/testing/audit-fixtures";
import { ApiError } from "@/shared/api";
import { waitForStory, withRouter } from "../../../../.storybook/router";

const newestFirst = [...sampleAuditRecords].reverse().map(summaryOf);

const loaded = {
  status: "success",
  records: newestFirst,
  hasMore: false,
  loadingMore: false,
  loadMoreError: null,
  loadMore: fn(),
} as const;

const meta = {
  title: "Audit/Audit log",
  component: AuditLogView,
  decorators: [withRouter("/audit")],
  args: {
    search: {},
    onSearchChange: fn(),
    records: loaded,
    chain: {
      verification: { status: "success", result: intactChain() },
      verifying: false,
      verify: fn(),
    },
    trailExport: { pending: false, start: fn() },
  },
} satisfies Meta<typeof AuditLogView>;

export default meta;
type Story = StoryObj<typeof meta>;

/**
 * The auditor's view of one case's trail: the chain verified, with when it was checked and the last hash to keep, the
 * filters, the export of the case's trail, and the case's records newest first.
 */
export const Auditor: Story = {
  tags: ["visual"],
  args: {
    search: { caseId: auditCaseId },
    records: {
      ...loaded,
      records: newestFirst.filter((record) => record.caseId === auditCaseId),
    },
  },
  play: async ({ canvas, canvasElement, args, userEvent }) => {
    await waitForStory(canvasElement);
    const chain = canvas.getByRole("region", { name: "Hash chain" });
    await expect(within(chain).getByText("Chain verified")).toBeVisible();
    await expect(chain).toHaveTextContent("Checked 4 Dec 2026, 09:30:00 UTC");
    await expect(canvas.getByLabelText("Case ID")).toHaveValue(auditCaseId);
    await userEvent.click(
      canvas.getByRole("button", {
        name: "Export the case's audit trail (CSV)",
      }),
    );
    await expect(args.trailExport?.start).toHaveBeenCalledWith(auditCaseId);
    await userEvent.click(
      within(chain).getByRole("button", { name: "Verify again" }),
    );
    await expect(args.chain?.verify).toHaveBeenCalled();
  },
};

/** The operations manager reads the log: no chain verification and no export (`audit.read` only). */
export const OperationsManager: Story = {
  args: { chain: undefined, trailExport: undefined },
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(
      canvas.queryByRole("region", { name: "Hash chain" }),
    ).toBeNull();
    await expect(canvas.queryByRole("button", { name: /Export/ })).toBeNull();
    await expect(canvas.getAllByRole("row")).toHaveLength(6);
  },
};

/** A broken chain: the badge says so in words, with the first broken link and why. */
export const ChainBroken: Story = {
  args: {
    chain: {
      verification: { status: "success", result: brokenChain },
      verifying: false,
      verify: fn(),
    },
  },
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    const chain = canvas.getByRole("region", { name: "Hash chain" });
    await expect(within(chain).getByText("Chain broken")).toBeVisible();
    await expect(within(chain).getByRole("alert")).toHaveTextContent(
      "First broken link: record #3.",
    );
  },
};

/** Without a case filter the export says how to get one; more pages to load. */
export const NoCaseFilter: Story = {
  args: {
    records: {
      ...loaded,
      records: buildAuditRecords(25).reverse().map(summaryOf),
      hasMore: true,
    },
  },
  play: async ({ canvas, canvasElement, args, userEvent }) => {
    await waitForStory(canvasElement);
    await expect(
      canvas.getByText(/To export a case's audit trail as CSV/),
    ).toBeVisible();
    await userEvent.click(canvas.getByRole("button", { name: "Load more" }));
    if (args.records.status === "success") {
      await expect(args.records.loadMore).toHaveBeenCalled();
    }
  },
};

/** Loading: the list and the chain each have a placeholder, announced once. */
export const Loading: Story = {
  args: {
    records: { status: "pending" },
    chain: {
      verification: { status: "pending" },
      verifying: true,
      verify: fn(),
    },
  },
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(canvas.getAllByRole("status")).toHaveLength(2);
    await expect(
      canvas.getByRole("button", { name: "Verifying…" }),
    ).toBeDisabled();
  },
};

/** No record matches the filters: one click clears them. */
export const NoMatch: Story = {
  args: {
    search: { eventType: "carebridge.coordination.appointment-missed" },
    records: { ...loaded, records: [] },
  },
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(
      canvas.getByRole("heading", {
        level: 3,
        name: "No records match these filters",
      }),
    ).toBeVisible();
  },
};

/** The list and the verification failed: each shows its problem. */
export const Failed: Story = {
  args: {
    records: {
      status: "error",
      error: new ApiError({ status: 503, title: "Service Unavailable" }),
      retry: fn(),
    },
    chain: {
      verification: {
        status: "error",
        error: new ApiError({ status: 500, title: "Internal Server Error" }),
      },
      verifying: false,
      verify: fn(),
    },
  },
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(canvas.getAllByRole("alert")).toHaveLength(2);
  },
};
