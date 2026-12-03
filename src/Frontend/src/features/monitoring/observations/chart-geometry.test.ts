import { describe, expect, it } from "vitest";
import {
  bandRegions,
  linearScale,
  niceTicks,
  timeTicks,
  valueDomain,
} from "@/features/monitoring/observations/chart-geometry";
import { catalogType } from "@/features/monitoring/testing/observation-fixtures";

const systolic = catalogType("8480-6");
const heartRate = catalogType("8867-4");
const spo2 = catalogType("59408-5");

describe("valueDomain", () => {
  it("spans the readings and the band limits, with a margin", () => {
    expect(
      valueDomain([120, 130], systolic.thresholdRule, systolic.plausibleRange),
    ).toEqual([114, 186]);
  });

  it("stays inside the plausible range", () => {
    expect(
      valueDomain([97, 99], spo2.thresholdRule, spo2.plausibleRange),
    ).toEqual([89, 100]);
  });

  it("keeps a margin around a single reading of a type without bands", () => {
    const weight = catalogType("29463-7");
    expect(valueDomain([82.4], null, weight.plausibleRange)).toEqual([
      81.4, 83.4,
    ]);
  });
});

describe("niceTicks", () => {
  it("picks round steps", () => {
    expect(niceTicks(114, 186)).toEqual([120, 140, 160, 180]);
    expect(niceTicks(81.4, 83.4)).toEqual([81.5, 82, 82.5, 83]);
  });

  it("gives one tick for an empty span", () => {
    expect(niceTicks(5, 5)).toEqual([5]);
  });
});

describe("bandRegions", () => {
  it("shades nested bands from each limit to the next, more severe one", () => {
    const regions = bandRegions(systolic.thresholdRule, [114, 186]);
    expect(
      regions.map(({ severity, low, high }) => [severity, low, high]),
    ).toEqual([
      ["medium", 140, 160],
      ["high", 160, 180],
      ["critical", 180, 186],
    ]);
  });

  it("shades below bands downwards and leaves out bands beyond the domain", () => {
    expect(
      bandRegions(spo2.thresholdRule, [92, 100]).map(
        ({ severity, low, high }) => [severity, low, high],
      ),
    ).toEqual([["high", 92, 94]]);
  });

  it("shades both directions of one rule", () => {
    expect(
      bandRegions(heartRate.thresholdRule, [40, 130]).map(
        ({ band, low, high }) => [band.title, low, high],
      ),
    ).toEqual([
      ["High heart rate", 120, 130],
      ["Low heart rate", 40, 50],
    ]);
  });

  it("shades nothing without a threshold rule", () => {
    expect(bandRegions(null, [0, 10])).toEqual([]);
  });
});

describe("scales", () => {
  it("maps a domain linearly, and an empty one to the middle", () => {
    const y = linearScale([0, 100], 200, 0);
    expect(y(25)).toBe(150);
    expect(linearScale([5, 5], 0, 10)(5)).toBe(5);
  });
});

describe("timeTicks", () => {
  const at = (iso: string) => Date.parse(iso);
  const iso = (ticks: number[]) =>
    ticks.map((tick) => new Date(tick).toISOString().slice(0, 16));

  it("marks each midnight (UTC) of a week", () => {
    const { ticks, withHours } = timeTicks(
      at("2026-11-26T10:00Z"),
      at("2026-12-03T10:00Z"),
    );
    expect(iso(ticks)).toEqual([
      "2026-11-27T00:00",
      "2026-11-28T00:00",
      "2026-11-29T00:00",
      "2026-11-30T00:00",
      "2026-12-01T00:00",
      "2026-12-02T00:00",
      "2026-12-03T00:00",
    ]);
    expect(withHours).toBe(false);
  });

  it("marks every 12 hours of 48 hours, with the hour", () => {
    const { ticks, withHours } = timeTicks(
      at("2026-12-01T10:00Z"),
      at("2026-12-03T10:00Z"),
    );
    expect(iso(ticks)).toEqual([
      "2026-12-01T12:00",
      "2026-12-02T00:00",
      "2026-12-02T12:00",
      "2026-12-03T00:00",
    ]);
    expect(withHours).toBe(true);
  });

  it("marks weeks over 30 days", () => {
    const { ticks } = timeTicks(
      at("2026-11-03T10:00Z"),
      at("2026-12-03T10:00Z"),
    );
    expect(ticks).toHaveLength(5);
    expect(ticks.every((tick) => tick % (7 * 24 * 60 * 60 * 1000) === 0)).toBe(
      true,
    );
  });
});
