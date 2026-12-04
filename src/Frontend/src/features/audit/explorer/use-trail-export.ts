import { useMutation } from "@tanstack/react-query";
import { toast } from "sonner";
import { exportAuditTrailMutationOptions } from "@/features/audit/api/audit-records";
import { toErrorNotice } from "@/shared/api";

/** The export as the explorer shows it: running or not, and how to start it. */
export interface TrailExport {
  pending: boolean;
  start: (caseId: string) => void;
}

/**
 * The export of a case's audit trail, with a toast that says what was saved (the file and how many records) or why it
 * failed. For the explorer page; its view takes the result (`TrailExport`), so the stories need no query client.
 */
export function useTrailExport(): TrailExport {
  const exporting = useMutation({
    ...exportAuditTrailMutationOptions(),
    onSuccess: ({ fileName, recordCount }) => {
      toast.success("Audit trail exported", {
        description: `${fileName}: ${recordCount === 1 ? "1 record" : `${String(recordCount)} records`}.`,
      });
    },
    onError: (error) => {
      const notice = toErrorNotice(error);
      toast.error(`Export failed: ${notice.title}`, {
        description: notice.description,
      });
    },
  });
  return {
    pending: exporting.isPending,
    start: (caseId) => {
      exporting.mutate(caseId);
    },
  };
}
