/**
 * The line coverage gates of the SPA (ADR-019 §3, test strategy §4.2), in one place: vitest.config.ts enforces them
 * and scripts/coverage-summary.ts shows them in the CI summary.
 */
export const coverageThresholds = {
  /** All of `src` that coverage includes, `src/features` included: a floor that catches untested glue code. */
  global: { lines: 60 },
  /** The bounded-context features, where the screens and their logic live: the ADR-019 gate. */
  features: { glob: "src/features/**", lines: 70 },
} as const;
