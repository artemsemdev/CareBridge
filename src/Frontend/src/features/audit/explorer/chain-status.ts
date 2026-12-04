import type {
  ChainBreak,
  VerifyAuditChainResponse,
} from "@/shared/api/generated/audit";

/** What each kind of broken link means (audit-log.md §4), as the chain card says it. */
export const chainBreakLabels: Record<ChainBreak, string> = {
  sequenceGap: "A record is missing: the next sequence number is not there.",
  previousHashMismatch:
    "The record does not link to the one before it: that one was replaced.",
  hashMismatch:
    "The record's stored fields no longer match its hash: it was changed.",
  unknownHashVersion:
    "The record claims a hash version this verifier does not know.",
};

/** The verification in its state: running, failed, or its result. */
export type ChainVerificationState =
  | { status: "pending" }
  | { status: "error"; error: unknown }
  | { status: "success"; result: VerifyAuditChainResponse };
