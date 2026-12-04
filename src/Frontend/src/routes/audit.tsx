import { createFileRoute } from "@tanstack/react-router";
import { requireNavAccess } from "@/app/routing/guards";
import { auditSearchSchema } from "@/features/audit";
import { AuditLogPage } from "@/features/audit/explorer/AuditLogPage";

/**
 * `/audit?caseId=&actorId=&eventType=&from=&to=&record=`: the audit explorer (#88), for `audit.read` (the operations
 * manager and the auditor). The search params are the filters and the record open in the detail sheet, validated by the
 * feature's schema. The page reads the records and, with `audit.verify`, the chain's status.
 */
export const Route = createFileRoute("/audit")({
  staticData: { breadcrumb: "Audit log" },
  validateSearch: auditSearchSchema,
  beforeLoad: (options) => requireNavAccess("audit", options),
  component: AuditLogPage,
});
