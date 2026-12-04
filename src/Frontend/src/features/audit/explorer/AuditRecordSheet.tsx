import { useQuery } from "@tanstack/react-query";
import { useEffect, useRef } from "react";
import { auditRecordQueryOptions } from "@/features/audit/api/audit-records";
import { AuditRecordDetails } from "@/features/audit/explorer/AuditRecordDetails";
import { isApiError } from "@/shared/api";
import { LoadingSkeleton } from "@/shared/states/LoadingSkeleton";
import { toProblemDetails } from "@/shared/states/problem";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetHeader,
  SheetTitle,
} from "@/shared/ui/sheet";

interface AuditRecordSheetProps {
  /** The record open in the sheet (the address's `record`), or `undefined` when it is closed. */
  recordId: string | undefined;
  onClose: () => void;
  onShowCase: (caseId: string) => void;
}

/** Moves the focus back to the record's link in the list, if it is on screen, when the sheet closes. */
function focusRecordLink(id: string | undefined) {
  if (id !== undefined) {
    document
      .querySelector<HTMLElement>(`[data-audit-record="${id}"] a`)
      ?.focus();
  }
}

/**
 * The record detail sheet (#88): open while the address names a record (`/audit?record=<id>`), so it deep-links and
 * survives a reload. It reads the record with its payload and hashes (`GET /v1/audit-records/{id}`). Escape, the close
 * button or a click outside closes it, and the focus returns to the record in the list.
 */
export function AuditRecordSheet({
  recordId,
  onClose,
  onShowCase,
}: AuditRecordSheetProps) {
  const query = useQuery({
    ...auditRecordQueryOptions(recordId ?? ""),
    enabled: recordId !== undefined,
  });
  // The address has lost the record by the time the sheet hands the focus back: remember which one was open.
  const lastRecordId = useRef(recordId);
  useEffect(() => {
    if (recordId !== undefined) {
      lastRecordId.current = recordId;
    }
  }, [recordId]);
  const record = query.data;

  return (
    <Sheet
      open={recordId !== undefined}
      onOpenChange={(open) => {
        if (!open) {
          onClose();
        }
      }}
    >
      <SheetContent
        className="overflow-y-auto sm:max-w-xl"
        onCloseAutoFocus={(event) => {
          event.preventDefault();
          focusRecordLink(lastRecordId.current);
        }}
      >
        <SheetHeader>
          <SheetTitle>
            {record === undefined
              ? "Audit record"
              : `Audit record #${String(record.sequence)}`}
          </SheetTitle>
          <SheetDescription>
            {record?.eventType ??
              "The recorded event, its payload and its link in the hash chain."}
          </SheetDescription>
        </SheetHeader>
        <div className="px-4 pb-4">
          {query.isPending ? (
            <LoadingSkeleton
              variant="list"
              rows={4}
              label="Loading the record…"
            />
          ) : query.isError ? (
            <ProblemDetailsAlert
              problem={
                isApiError(query.error) && query.error.status === 404
                  ? {
                      title: "Record not found",
                      status: 404,
                      detail:
                        "There is no audit record with this ID. It may have been mistyped.",
                    }
                  : toProblemDetails(query.error)
              }
            />
          ) : (
            <AuditRecordDetails record={query.data} onShowCase={onShowCase} />
          )}
        </div>
      </SheetContent>
    </Sheet>
  );
}
