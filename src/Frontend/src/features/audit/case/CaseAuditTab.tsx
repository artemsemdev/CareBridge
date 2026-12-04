import { Link } from "@tanstack/react-router";
import { ScrollTextIcon } from "lucide-react";
import { useId } from "react";
import { Button } from "@/shared/ui/button";

/**
 * The Audit tab of a case (#88), for `audit.read`: where the case's audit trail is, the audit log filtered to the case.
 * The log is its own screen (`/audit?caseId=`), with the record details there; the tab does not repeat it.
 */
export function CaseAuditTab({ caseId }: { caseId: string }) {
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-3">
      <h2 id={headingId} className="text-lg font-semibold">
        Audit trail
      </h2>
      <p className="max-w-prose text-sm text-muted-foreground">
        Every change to this case, and every read of it, is recorded in the
        tamper-evident audit log: who acted, when, and the event as it was
        published.
      </p>
      <Button variant="outline" className="self-start" asChild>
        <Link to="/audit" search={{ caseId }}>
          <ScrollTextIcon aria-hidden="true" />
          Open the case&apos;s audit trail
        </Link>
      </Button>
    </section>
  );
}
