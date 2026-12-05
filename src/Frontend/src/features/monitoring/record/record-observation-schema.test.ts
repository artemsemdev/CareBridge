/// <reference types="node" />
import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";
import {
  effectiveAtBounds,
  emptyRecordObservationForm,
  recordObservationFields,
  recordObservationMessages,
  recordObservationSchema,
} from "@/features/monitoring/record/record-observation-schema";
import type { RecordObservationFormValues } from "@/features/monitoring/record/record-observation-schema";
import {
  catalogType,
  fixtureNow,
  observationCatalog,
} from "@/features/monitoring/testing/observation-fixtures";
import { repoPath } from "@/test/repo-path";

// The form's rules are written by hand from the domain's (record-observation-schema.ts explains why), with the units
// and ranges taken from the catalog. These tests check them against the test catalog and keep the fields and the
// stated rules in step with the OpenAPI document the client is generated from.

const now = new Date(fixtureNow);
const schema = recordObservationSchema(observationCatalog, now);

function issues(values: Partial<RecordObservationFormValues>) {
  const result = schema.safeParse({
    ...emptyRecordObservationForm(now),
    code: "8867-4",
    value: "72",
    ...values,
  });
  if (result.success) {
    return {};
  }
  const messages: Record<string, string> = {};
  for (const issue of result.error.issues) {
    messages[String(issue.path[0])] ??= issue.message;
  }
  return messages;
}

describe("recordObservationSchema", () => {
  it("submits the code, the value as a number and the time in UTC", () => {
    expect(
      schema.parse({
        code: "8310-5",
        value: " 37.55 ",
        effectiveAt: "2026-12-03T08:30",
      }),
    ).toEqual({
      code: "8310-5",
      value: 37.55,
      effectiveAt: "2026-12-03T08:30:00.000Z",
    });
  });

  it("starts empty, taken now to the minute", () => {
    expect(emptyRecordObservationForm(now)).toEqual({
      code: "",
      value: "",
      effectiveAt: "2026-12-03T10:00",
    });
  });

  it("asks for a type, a value and a time", () => {
    expect(issues({ code: "", value: "", effectiveAt: "" })).toEqual({
      code: recordObservationMessages.codeRequired,
      value: recordObservationMessages.valueRequired,
      effectiveAt: recordObservationMessages.effectiveAtRequired,
    });
  });

  it.each(["seventy", "72,5", "1e2", "--3"])(
    "refuses %s as a value",
    (value) => {
      expect(issues({ value })).toEqual({
        value: recordObservationMessages.valueNotNumber,
      });
    },
  );

  it("allows at most 2 decimal places", () => {
    expect(issues({ code: "29463-7", value: "82.45" })).toEqual({});
    expect(issues({ code: "29463-7", value: "82.456" })).toEqual({
      value: "A value has at most 2 decimal places.",
    });
  });

  it.each([
    ["8867-4", "19", "20", "300", "301"],
    ["59408-5", "49.99", "50", "100", "100.01"],
    ["8310-5", "29.9", "30", "45", "45.1"],
  ])(
    "takes the plausible range of %s from the catalog, bounds included",
    (code, below, minimum, maximum, above) => {
      const message = recordObservationMessages.valueImplausible(
        catalogType(code),
      );
      expect(issues({ code, value: below })).toEqual({ value: message });
      expect(issues({ code, value: minimum })).toEqual({});
      expect(issues({ code, value: maximum })).toEqual({});
      expect(issues({ code, value: above })).toEqual({ value: message });
    },
  );

  it("words the range as the domain does", () => {
    expect(
      recordObservationMessages.valueImplausible(catalogType("8867-4")),
    ).toBe(
      "The value is not a plausible Heart rate: it must be from 20 to 300 /min.",
    );
  });

  it("accepts a time up to 5 minutes ahead and up to 365 days old", () => {
    expect(issues({ effectiveAt: "2026-12-03T10:05" })).toEqual({});
    expect(issues({ effectiveAt: "2026-12-03T10:06" })).toEqual({
      effectiveAt: recordObservationMessages.effectiveAtFuture,
    });
    expect(issues({ effectiveAt: "2025-12-03T10:00" })).toEqual({});
    expect(issues({ effectiveAt: "2025-12-03T09:59" })).toEqual({
      effectiveAt: recordObservationMessages.effectiveAtTooOld,
    });
    expect(effectiveAtBounds(now)).toEqual({
      min: "2025-12-03T10:00",
      max: "2026-12-03T10:05",
    });
  });
});

interface SchemaObject {
  required?: string[];
  properties?: Record<string, { description?: string }>;
}

// The snapshot openapi.config.ts generates the client from (paths relative to src/Frontend, where Vitest runs).
const document = JSON.parse(
  readFileSync(repoPath("contracts/openapi/monitoring.v1.json"), "utf8"),
) as { components: { schemas: Record<string, SchemaObject> } };

describe("the record form and the OpenAPI document", () => {
  const request = document.components.schemas.RecordObservationRequest;

  it("names required fields of RecordObservationRequest", () => {
    for (const field of recordObservationFields) {
      expect(request?.required).toContain(field);
    }
    // The rest the form fills in itself: the case, the type's unit and the manual source.
    expect(
      request?.required?.filter(
        (field) =>
          !(recordObservationFields as readonly string[]).includes(field),
      ),
    ).toEqual(["caseId", "unit", "source"]);
  });

  it("states the rules the form applies", () => {
    expect(request?.properties?.value?.description).toContain(
      "at most 2 decimal places",
    );
    expect(request?.properties?.effectiveAt?.description).toContain(
      "At most 5 minutes ahead of the server's clock and at most 365 days old",
    );
  });
});
