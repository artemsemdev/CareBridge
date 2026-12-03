import { describe, expect, it } from "vitest";
import { SubmissionKey } from "@/features/care-management/intake/submission-key";

function counter() {
  let next = 0;
  return () => {
    next += 1;
    return `key-${String(next)}`;
  };
}

describe("SubmissionKey", () => {
  it("keeps the key while the same values are submitted again", () => {
    const keys = new SubmissionKey(counter());
    const request = { patientRef: "PT-000123", primaryDiagnosis: "I50.9" };

    expect(keys.for(request)).toBe("key-1");
    expect(keys.for({ ...request })).toBe("key-1");
  });

  it("makes a new key for other values, and after a reset", () => {
    const keys = new SubmissionKey(counter());

    expect(keys.for({ patientRef: "PT-000123" })).toBe("key-1");
    expect(keys.for({ patientRef: "PT-000124" })).toBe("key-2");
    keys.reset();
    expect(keys.for({ patientRef: "PT-000124" })).toBe("key-3");
  });

  it("makes UUIDs by default", () => {
    expect(new SubmissionKey().for({})).toMatch(
      /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/,
    );
  });
});
