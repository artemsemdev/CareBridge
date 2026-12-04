/**
 * The OpenAPI documents the SPA's API client is generated from (`pnpm api:generate`, scripts/api/generate.ts).
 * Adding a bounded context is one entry here, then `pnpm api:generate`; see README.md, "API client".
 */
export interface ApiContextConfig {
  /**
   * The context's name in kebab-case: the BFF route segment (`/api/<name>/...`, ADR-018) and the name of the
   * generated files (`src/shared/api/generated/<name>.ts`).
   */
  name: string;
  /**
   * The OpenAPI document, relative to src/Frontend. For a real context, the snapshot its build commits in
   * `contracts/openapi/<name>.v1.json` (docs/developer/api-conventions.md §6).
   */
  source: string;
  /**
   * The prefix of the service's own routes, which the BFF route `/api/<name>` replaces: the service's
   * `/api/v1/cases` is `/api/<name>/v1/cases` for the SPA, and `/v1/cases` in the generated `paths`. Default `/api`.
   */
  servicePathPrefix?: string;
  /** Marks a document that is not a product context: written into the generated files' header. */
  example?: string;
}

export const apiContexts: readonly ApiContextConfig[] = [
  {
    name: "sample-context",
    source: "src/shared/api/__fixtures__/sample-context.v1.json",
    example:
      "the carebridge-context template's SampleContext, which proves the pipeline until the first real context (M3). Not a product feature.",
  },
  // The M3 contexts, one line each.
  {
    name: "care-management",
    source: "../../contracts/openapi/care-management.v1.json",
  },
  // The M4 contexts.
  {
    name: "monitoring",
    source: "../../contracts/openapi/monitoring.v1.json",
  },
  // The M5 contexts.
  {
    name: "coordination",
    source: "../../contracts/openapi/coordination.v1.json",
  },
  {
    name: "notifications",
    source: "../../contracts/openapi/notifications.v1.json",
  },
  // The M6 contexts.
  {
    name: "insights",
    source: "../../contracts/openapi/insights.v1.json",
  },
  {
    name: "audit",
    source: "../../contracts/openapi/audit.v1.json",
  },
];
