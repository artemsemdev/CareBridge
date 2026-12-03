import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useNavigate } from "@tanstack/react-router";
import { PlusIcon } from "lucide-react";
import { useRef, useState } from "react";
import { toast } from "sonner";
import { openCaseMutationOptions } from "@/features/care-management/api/cases";
import { CaseIntakeForm } from "@/features/care-management/intake/CaseIntakeForm";
import type { OpenCaseFormOutput } from "@/features/care-management/intake/open-case-schema";
import { SubmissionKey } from "@/features/care-management/intake/submission-key";
import { Button } from "@/shared/ui/button";
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetHeader,
  SheetTitle,
  SheetTrigger,
} from "@/shared/ui/sheet";

/**
 * The "New case" button and the intake form in a sheet. On `201` the API's answer (the case with its activated care
 * plan) seeds the case's query (`openCaseMutationOptions`) and the app goes straight to the case's page, which shows it
 * without waiting for another request. Each submission carries an `Idempotency-Key`; submitting the same values again
 * after a failure reuses it, so a retry never opens a second case (`SubmissionKey`).
 *
 * The page shows it only to users with `cases.write` (care coordinators, ADR-018 §4); the API checks the permission
 * itself.
 */
export function NewCaseSheet() {
  const [open, setOpen] = useState(false);
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const openCase = useMutation(openCaseMutationOptions(queryClient));
  const submissionKey = useRef<SubmissionKey | null>(null);

  function changeOpen(next: boolean) {
    // A form opened again is a new submission, with a new key.
    submissionKey.current = null;
    setOpen(next);
  }

  async function submit(request: OpenCaseFormOutput) {
    submissionKey.current ??= new SubmissionKey();
    const { data: opened } = await openCase.mutateAsync({
      request,
      idempotencyKey: submissionKey.current.for(request),
    });
    changeOpen(false);
    toast.success(`Case opened for ${opened.patientRef}`);
    await navigate({ to: "/cases/$caseId", params: { caseId: opened.id } });
  }

  return (
    <Sheet open={open} onOpenChange={changeOpen}>
      <SheetTrigger asChild>
        <Button>
          <PlusIcon aria-hidden="true" />
          New case
        </Button>
      </SheetTrigger>
      <SheetContent className="overflow-y-auto sm:max-w-md">
        <SheetHeader>
          <SheetTitle>New case</SheetTitle>
          <SheetDescription>
            Opens a post-discharge case and activates the care plan for its
            diagnosis.
          </SheetDescription>
        </SheetHeader>
        <div className="px-4 pb-4">
          <CaseIntakeForm
            onSubmit={submit}
            onCancel={() => {
              changeOpen(false);
            }}
          />
        </div>
      </SheetContent>
    </Sheet>
  );
}
