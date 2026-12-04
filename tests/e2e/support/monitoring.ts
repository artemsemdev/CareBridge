import { randomUUID } from "node:crypto";
import { expect } from "@playwright/test";
import type { Seed } from "./seed.ts";

/** A reading the seeders record: a catalog code, its UCUM unit and a value. */
export interface SeedReading {
  code: string;
  unit: string;
  value: number;
}

/** Readings that each raise an alert of their own rule (src/Contexts/Monitoring/Monitoring.Domain/Rules/Definitions). */
export const abnormalReadings = {
  /** `threshold.heart-rate`: above 120 /min is High ("High heart rate"). */
  highHeartRate: { code: "8867-4", unit: "/min", value: 135 },
  /** `threshold.systolic-blood-pressure`: above 180 mm[Hg] is Critical ("Critical systolic blood pressure"). */
  criticalSystolic: { code: "8480-6", unit: "mm[Hg]", value: 185 },
  /** `threshold.oxygen-saturation`: below 94 % is High ("Low oxygen saturation"). */
  lowOxygen: { code: "59408-5", unit: "%", value: 92 },
} as const satisfies Record<string, SeedReading>;

/**
 * Records a reading through the BFF as the seed's persona (`POST /api/monitoring/v1/observations`,
 * `observations.record`), taken now, entered by hand. Readings are never deleted (the API has no delete); the case is
 * the test's own.
 */
export async function recordReading(
  seed: Seed,
  caseId: string,
  reading: SeedReading,
): Promise<void> {
  const response = await seed.api.post("/api/monitoring/v1/observations", {
    data: {
      caseId,
      ...reading,
      effectiveAt: new Date().toISOString(),
      source: "manual",
    },
    headers: { "Idempotency-Key": randomUUID() },
  });
  expect(response.status(), await response.text()).toBe(201);
}

/** What a test reads of an alert (`AlertResponse` in contracts/openapi/monitoring.v1.json). */
export interface SeededAlert {
  id: string;
  title: string;
  severity: string;
  status: string;
  /** When the rules raised it (ISO 8601, the Monitoring API's clock). */
  raisedAt: string;
}

/**
 * Waits until the rules have raised `count` unresolved alerts for the case (`GET /api/monitoring/v1/alerts?caseId=`):
 * they are raised asynchronously after the reading's request (ADR-014: 30 seconds at p95). Returns them in triage
 * order.
 */
export async function waitForAlerts(
  seed: Seed,
  caseId: string,
  count: number,
): Promise<SeededAlert[]> {
  let alerts: SeededAlert[] = [];
  await expect
    .poll(
      async () => {
        const response = await seed.api.get(
          `/api/monitoring/v1/alerts?caseId=${caseId}&status=open&status=acknowledged`,
        );
        expect(response.status(), await response.text()).toBe(200);
        alerts = ((await response.json()) as { items: SeededAlert[] }).items;
        return alerts.length;
      },
      { timeout: 60_000, intervals: [1_000] },
    )
    .toBe(count);
  return alerts;
}
