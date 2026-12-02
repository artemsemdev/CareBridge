import { CircleAlertIcon } from "lucide-react";
import type { ReactNode } from "react";
import type { ProblemDetails } from "@/shared/api/problem-details";
import { validationErrors } from "@/shared/states/problem";
import { Alert, AlertDescription, AlertTitle } from "@/shared/ui/alert";

interface ProblemDetailsAlertProps {
  problem: ProblemDetails;
  /** A way out, usually a "Try again" button. */
  action?: ReactNode;
  className?: string;
}

/**
 * Shows an RFC 9457 problem: its title and HTTP status, the detail, the validation messages per field (`errors`) and
 * the trace ID, which support uses to find the request in the traces and logs.
 */
export function ProblemDetailsAlert({
  problem,
  action,
  className,
}: ProblemDetailsAlertProps) {
  const errors = validationErrors(problem);
  return (
    <Alert variant="destructive" className={className}>
      <CircleAlertIcon aria-hidden="true" />
      <AlertTitle>
        {problem.title ?? "Something went wrong"}
        {problem.status !== undefined && (
          <span className="font-normal"> (HTTP {problem.status})</span>
        )}
      </AlertTitle>
      <AlertDescription className="flex flex-col gap-2">
        {problem.detail !== undefined && <p>{problem.detail}</p>}
        {errors.length > 0 && (
          <ul aria-label="Validation errors" className="list-disc pl-5">
            {errors.map(({ field, messages }) => (
              <li key={field}>
                <span className="font-medium">{field}:</span>{" "}
                {messages.join(" ")}
              </li>
            ))}
          </ul>
        )}
        {problem.traceId !== undefined && (
          <p className="text-muted-foreground">
            Reference: <code className="font-mono">{problem.traceId}</code>
          </p>
        )}
        {action !== undefined && (
          <div className="pt-1 text-foreground">{action}</div>
        )}
      </AlertDescription>
    </Alert>
  );
}
