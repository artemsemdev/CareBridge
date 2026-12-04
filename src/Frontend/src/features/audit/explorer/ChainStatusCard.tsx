import { RefreshCwIcon } from "lucide-react";
import { useId } from "react";
import { chainBreakLabels } from "@/features/audit/explorer/chain-status";
import type { ChainVerificationState } from "@/features/audit/explorer/chain-status";
import { formatInstant } from "@/features/audit/explorer/format";
import type { VerifyAuditChainResponse } from "@/shared/api/generated/audit";
import { LoadingSkeleton } from "@/shared/states/LoadingSkeleton";
import { toProblemDetails } from "@/shared/states/problem";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import { Button } from "@/shared/ui/button";
import { Card, CardContent } from "@/shared/ui/card";
import { StatusBadge } from "@/shared/ui/status-badge";

interface ChainStatusCardProps {
  verification: ChainVerificationState;
  onVerify: () => void;
  verifying: boolean;
}

/**
 * The hash chain's status (#88), for `audit.verify`: "Chain verified" or "Chain broken" as a badge with its own icon and
 * words, the first broken link and why, how many records were checked and when. The last sequence and hash are shown
 * so the auditor can keep them: the chain cannot show removed newest records (audit-log.md §5), a later check can.
 */
export function ChainStatusCard({
  verification,
  onVerify,
  verifying,
}: ChainStatusCardProps) {
  const headingId = useId();
  return (
    <Card aria-labelledby={headingId} role="region" className="gap-3 py-4">
      <CardContent className="flex flex-col gap-3 px-4">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 id={headingId} className="font-semibold">
            Hash chain
          </h2>
          <Button
            variant="outline"
            size="sm"
            disabled={verifying}
            onClick={onVerify}
          >
            <RefreshCwIcon aria-hidden="true" />
            {verifying ? "Verifying…" : "Verify again"}
          </Button>
        </div>
        {verification.status === "pending" ? (
          <LoadingSkeleton
            variant="list"
            rows={1}
            label="Verifying the hash chain…"
          />
        ) : verification.status === "error" ? (
          <ProblemDetailsAlert problem={toProblemDetails(verification.error)} />
        ) : (
          <ChainResult result={verification.result} />
        )}
      </CardContent>
    </Card>
  );
}

function ChainResult({ result }: { result: VerifyAuditChainResponse }) {
  const count = Number(result.recordCount);
  const records = count === 1 ? "1 record" : `${String(count)} records`;
  return (
    <div className="flex flex-col gap-2 text-sm">
      <p className="flex flex-wrap items-center gap-2">
        {result.status === "intact" ? (
          <StatusBadge tone="success">Chain verified</StatusBadge>
        ) : (
          <StatusBadge tone="critical">Chain broken</StatusBadge>
        )}
        <span className="text-muted-foreground">
          Checked {formatInstant(result.verifiedAt)}
        </span>
      </p>
      {result.brokenAt === null ? (
        <p>
          All {records} link to the one before and match their hashes, up to
          record #{String(result.lastSequence)}.
        </p>
      ) : (
        <div role="alert" className="flex flex-col gap-1">
          <p className="font-medium">
            First broken link: record #{String(result.brokenAt.sequence)}.{" "}
            {chainBreakLabels[result.brokenAt.reason]}
          </p>
          <p className="text-muted-foreground">
            {result.brokenAt.explanation} The {records} before it verified.
          </p>
        </div>
      )}
      {count > 0 && (
        <p className="text-muted-foreground">
          Last hash{" "}
          <code className="font-mono text-xs break-all text-foreground">
            {result.lastHash}
          </code>{" "}
          at record #{String(result.lastSequence)}. Keep it: a later check that
          ends earlier, or with another hash there, shows removed records.
        </p>
      )}
    </div>
  );
}
