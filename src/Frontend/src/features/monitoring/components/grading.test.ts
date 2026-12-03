import { describe, expect, it } from "vitest";
import {
  describeBand,
  formatValue,
  gradeReading,
  gradeReadings,
  summarizeReadings,
  toNumber,
} from "@/features/monitoring/components/grading";
import {
  buildObservation,
  catalogType,
} from "@/features/monitoring/testing/observation-fixtures";

// The screen's grading against the test catalog, a copy of the bands written out from the monitoring README: a band
// holds the values strictly beyond its limit, and the most severe band that holds a value wins.

const heartRate = catalogType("8867-4").thresholdRule;
const systolic = catalogType("8480-6").thresholdRule;
const spo2 = catalogType("59408-5").thresholdRule;
const temperature = catalogType("8310-5").thresholdRule;

describe("gradeReading", () => {
  it.each([
    [140, null],
    [140.01, "medium"],
    [160, "medium"],
    [160.01, "high"],
    [180, "high"],
    [185, "critical"],
  ] as const)("grades a systolic %d as %s", (value, severity) => {
    expect(gradeReading(value, systolic)?.severity ?? null).toBe(severity);
  });

  it.each([
    [49, "high", "Low heart rate"],
    [50, null, undefined],
    [120, null, undefined],
    [121, "high", "High heart rate"],
  ] as const)(
    "grades a heart rate of %d as %s, in both directions",
    (value, severity, title) => {
      const grade = gradeReading(value, heartRate);
      expect(grade?.severity ?? null).toBe(severity);
      expect(grade?.band.title).toBe(title);
    },
  );

  it.each([
    [94, null],
    [93.99, "high"],
    [90, "high"],
    [89, "critical"],
  ] as const)("grades an SpO2 of %d as %s", (value, severity) => {
    expect(gradeReading(value, spo2)?.severity ?? null).toBe(severity);
  });

  it("grades a decimal limit exactly", () => {
    expect(gradeReading(38.5, temperature)).toBeNull();
    expect(gradeReading(38.51, temperature)?.severity).toBe("medium");
  });

  it("does not grade a type without a threshold rule", () => {
    expect(gradeReading(200, null)).toBeNull();
  });

  it("reads a limit the API sends as a numeric string", () => {
    const rule = {
      id: "threshold.test",
      version: "1",
      title: "Test",
      normalRange: { minimum: "0", maximum: "10" },
      bands: [
        {
          severity: "high" as const,
          direction: "above" as const,
          limit: "10",
          title: "High",
        },
      ],
    };
    expect(gradeReading(10.5, rule)?.severity).toBe("high");
    expect(toNumber("82.45")).toBe(82.45);
  });
});

describe("summarizeReadings", () => {
  it("summarizes the latest reading, the range and the abnormal ones by severity", () => {
    const readings = [148, 186, 120, 165, 131].map((value, index) =>
      buildObservation("8480-6", value, index * 12),
    );
    const summary = summarizeReadings(gradeReadings(readings, systolic));

    expect(summary?.latest.value).toBe(148);
    expect(summary?.latest.grade?.severity).toBe("medium");
    expect(summary?.minimum).toBe(120);
    expect(summary?.maximum).toBe(186);
    expect(summary?.count).toBe(5);
    expect(summary?.abnormal).toEqual([
      { severity: "critical", count: 1 },
      { severity: "high", count: 1 },
      { severity: "medium", count: 1 },
    ]);
  });

  it("has nothing to summarize without readings", () => {
    expect(summarizeReadings([])).toBeUndefined();
  });
});

describe("formatting", () => {
  it("writes a band and a value as the API stores them", () => {
    const [low] = spo2?.bands.toReversed() ?? [];
    expect(low === undefined ? "" : describeBand(low, "%")).toBe("below 94 %");
    expect(formatValue(72)).toBe("72");
    expect(formatValue(37.5)).toBe("37.5");
    expect(formatValue(1234.567)).toBe("1234.57");
  });
});
