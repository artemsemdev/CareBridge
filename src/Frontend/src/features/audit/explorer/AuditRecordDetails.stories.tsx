import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn } from "storybook/test";
import { AuditRecordDetails } from "@/features/audit/explorer/AuditRecordDetails";
import {
  auditCaseId,
  sampleAuditRecords,
} from "@/features/audit/testing/audit-fixtures";

const accessRecord = sampleAuditRecords[3] ?? sampleAuditRecords[0];
if (accessRecord === undefined) {
  throw new Error("The audit fixtures have no records.");
}

const meta = {
  title: "Audit/Audit record",
  component: AuditRecordDetails,
  args: { record: accessRecord, onShowCase: fn() },
} satisfies Meta<typeof AuditRecordDetails>;

export default meta;
type Story = StoryObj<typeof meta>;

/**
 * An access record (#85) in the detail sheet: who read the case, through which route and why, as ids and codes; the
 * payload as recorded, scrollable with the keyboard; and its link in the hash chain.
 */
export const AccessRecord: Story = {
  play: async ({ canvas, args, userEvent }) => {
    await expect(
      canvas.getByRole("region", { name: "Payload" }),
    ).toHaveTextContent('"purposeCode": "treatment"');
    await expect(
      canvas.getByRole("region", { name: "Hash chain" }),
    ).toHaveTextContent(accessRecord.hash);
    await userEvent.click(
      canvas.getByRole("button", { name: "Show this case's records" }),
    );
    await expect(args.onShowCase).toHaveBeenCalledWith(auditCaseId);
  },
};

/** A record without a case or an actor says so, and offers no case filter. */
export const WithoutCase: Story = {
  args: {
    record: { ...accessRecord, caseId: null, actorId: null, traceId: null },
  },
  play: async ({ canvas }) => {
    await expect(
      canvas.queryByRole("button", { name: "Show this case's records" }),
    ).toBeNull();
    await expect(
      canvas.getByText("None: the event names no user"),
    ).toBeVisible();
  },
};
