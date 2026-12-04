import * as z from "zod/mini";
import {
  formatTimelineCategories,
  parseTimelineCategories,
} from "@/features/insights";
import { observationRanges } from "@/features/monitoring";
import type { Permission } from "@/shared/auth/types";

/** The sections of a case, in the order of its tabs. */
export const caseTabs = [
  "overview",
  "care-plan",
  "observations",
  "alerts",
  "tasks",
  "appointments",
  "timeline",
  "audit",
] as const;

export type CaseTab = (typeof caseTabs)[number];

export const caseTabLabels: Record<CaseTab, string> = {
  overview: "Overview",
  "care-plan": "Care plan",
  observations: "Observations",
  alerts: "Alerts",
  tasks: "Tasks",
  appointments: "Appointments",
  timeline: "Timeline",
  audit: "Audit",
};

/** The tabs whose data belongs to a bounded context that has not been rewritten yet (docs/v2/rewrite-plan.md). */
export type PlaceholderCaseTab = Exclude<
  CaseTab,
  | "overview"
  | "care-plan"
  | "observations"
  | "tasks"
  | "appointments"
  | "timeline"
  | "audit"
>;

export const placeholderCaseTabs = [
  "alerts",
] as const satisfies readonly PlaceholderCaseTab[];

/**
 * The tabs of another context's data, each listed only with its read permission (else a link opens the Overview). The
 * Audit tab links to the audit log filtered to the case, which needs `audit.read` (the operations manager; the auditor
 * reads no case, ADR-018 §4).
 */
export const caseTabPermissions: Partial<Record<CaseTab, Permission>> = {
  observations: "observations.read",
  tasks: "coordination.read",
  appointments: "coordination.read",
  timeline: "insights.read",
  audit: "audit.read",
};

/** The tab a case opens on, which stays out of the address. */
export const defaultCaseTab: CaseTab = "overview";

export function isCaseTab(value: string): value is CaseTab {
  return (caseTabs as readonly string[]).includes(value);
}

/**
 * The search params of `/cases/$caseId`: the open tab (`/cases/{id}?tab=care-plan`), so a link, a bookmark or a reload
 * opens the same section. Overview, the default, has no param; an unknown tab falls back to it. The Observations tab
 * adds its charts' time range (`?tab=observations&range=48h`, monitoring's `observationRanges`); the default range,
 * 7 days, has no param, and an unknown one falls back to it. The Timeline tab adds its category filter
 * (`?tab=timeline&category=alert,task`, insights' `timelineCategories`): unknown categories are dropped and the rest
 * put in the filter's order; none, meaning every category, has no param.
 */
export const caseDetailSearchSchema = z.object({
  tab: z.catch(z.optional(z.enum(caseTabs)), undefined),
  range: z.catch(z.optional(z.enum(observationRanges)), undefined),
  category: z.catch(
    z.optional(
      z.pipe(
        z.string(),
        z.transform((value) =>
          formatTimelineCategories(parseTimelineCategories(value)),
        ),
      ),
    ),
    undefined,
  ),
});

export type CaseDetailSearch = z.infer<typeof caseDetailSearchSchema>;

/** The `tab` param for a tab: none for the default. */
export function toTabParam(tab: CaseTab): CaseTab | undefined {
  return tab === defaultCaseTab ? undefined : tab;
}
