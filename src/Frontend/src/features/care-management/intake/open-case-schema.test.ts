/// <reference types="node" />
import { readFileSync } from "node:fs";
import { describe, expect, expectTypeOf, it } from "vitest";
import {
  emptyOpenCaseForm,
  maxDischargeAgeInDays,
  normalizeDiagnosisCode,
  openCaseFields,
  openCaseFieldsNotOffered,
  openCaseMessages,
  openCaseSchema,
  toIsoDate,
} from "@/features/care-management/intake/open-case-schema";
import type { OpenCaseFormOutput } from "@/features/care-management/intake/open-case-schema";
import type { OpenCaseRequest } from "@/shared/api/generated/care-management";
import { repoPath } from "@/test/repo-path";

// The intake schema is written by hand from the API's rules (open-case-schema.ts explains why). These tests keep it in
// step with the OpenAPI document the client is generated from, so a change to the API's request fails here.

const today = new Date(2026, 11, 3); // 3 December 2026, local time
const schema = openCaseSchema(today);

function issues(
  values: Partial<Record<(typeof openCaseFields)[number], string>>,
) {
  const result = schema.safeParse({ ...emptyOpenCaseForm, ...values });
  if (result.success) {
    return {};
  }
  // The first message per field, as the form shows it (React Hook Form's zodResolver).
  const messages: Record<string, string> = {};
  for (const issue of result.error.issues) {
    messages[String(issue.path[0])] ??= issue.message;
  }
  return messages;
}

interface SchemaObject {
  required?: string[];
  properties?: Record<string, { description?: string; format?: string }>;
}

// The snapshot openapi.config.ts generates the client from (paths relative to src/Frontend, where Vitest runs).
const document = JSON.parse(
  readFileSync(repoPath("contracts/openapi/care-management.v1.json"), "utf8"),
) as {
  components: { schemas: Record<string, SchemaObject> };
  paths: Record<
    string,
    Record<
      string,
      {
        requestBody?: { content: Record<string, { example?: unknown }> };
        responses: Record<
          string,
          { content?: Record<string, { example?: unknown }> }
        >;
      }
    >
  >;
};
const requestSchema = document.components.schemas.OpenCaseRequest ?? {};
const properties = requestSchema.properties ?? {};
const openCase = document.paths["/api/v1/cases"]?.post;

describe("the intake schema and the OpenAPI document", () => {
  it("has exactly the request's fields, all required, besides the ones it never offers", () => {
    expect([...Object.keys(properties)].sort()).toEqual(
      [...openCaseFields, ...openCaseFieldsNotOffered].sort(),
    );
    expect([...(requestSchema.required ?? [])].sort()).toEqual(
      [...openCaseFields].sort(),
    );
    expectTypeOf<OpenCaseFormOutput>().toExtend<OpenCaseRequest>();
  });

  it("never sends the client-chosen case id (#99), which the document makes optional", () => {
    expect(properties.id?.format).toBe("uuid");
    expect(requestSchema.required ?? []).not.toContain("id");
    expectTypeOf<OpenCaseFormOutput>().not.toHaveProperty("id");
    expect(
      schema.parse({
        patientRef: "PT-000123",
        primaryDiagnosis: "I50.9",
        dischargeDate: "2026-11-28",
        id: "0f8fad5b-d9cb-469f-a165-70867728950e",
      }),
    ).not.toHaveProperty("id");
  });

  it("applies the rules the document describes", () => {
    expect(properties.patientRef?.description).toContain(
      "PT- and 6 to 10 digits",
    );
    expect(properties.primaryDiagnosis?.description).toContain(
      "an ICD-10-CM code such as I50.9 (the undotted I509 is accepted too)",
    );
    expect(properties.dischargeDate?.format).toBe("date");
    expect(properties.dischargeDate?.description).toContain(
      `today or up to ${String(maxDischargeAgeInDays)} days ago`,
    );
  });

  it("accepts the document's request example", () => {
    const example = openCase?.requestBody?.content["application/json"]
      ?.example as OpenCaseRequest;

    // The example's discharge date is one day before the day it was written.
    expect(
      openCaseSchema(new Date(2026, 10, 29)).safeParse(example).success,
    ).toBe(true);
  });

  it("uses the API's message for the example's field error", () => {
    const problem = openCase?.responses["400"]?.content?.[
      "application/problem+json"
    ]?.example as { errors: Record<string, string[]> };

    expect(problem.errors.patientRef).toEqual([
      openCaseMessages.patientRefFormat,
    ]);
  });
});

describe("openCaseSchema", () => {
  it("normalizes a valid intake as the domain does", () => {
    expect(
      schema.parse({
        patientRef: " pt-000123 ",
        primaryDiagnosis: "i509",
        dischargeDate: "2026-11-28",
      }),
    ).toEqual({
      patientRef: "PT-000123",
      primaryDiagnosis: "I50.9",
      dischargeDate: "2026-11-28",
    });
  });

  it("requires every field", () => {
    expect(issues({})).toEqual({
      patientRef: openCaseMessages.patientRefRequired,
      primaryDiagnosis: openCaseMessages.diagnosisRequired,
      dischargeDate: openCaseMessages.dischargeDateRequired,
    });
  });

  it.each(["PT-12345", "PT-12345678901", "000123", "PX-000123", "Jane Doe"])(
    "refuses the patient reference %s",
    (patientRef) => {
      expect(issues({ patientRef }).patientRef).toBe(
        openCaseMessages.patientRefFormat,
      );
    },
  );

  it.each(["PT-000123", "PT-1234567890", "pt-000001"])(
    "accepts the patient reference %s",
    (patientRef) => {
      expect(issues({ patientRef }).patientRef).toBeUndefined();
    },
  );

  it.each(["I50.9", "M1A.0710", "U07.1", "J44", "e119"])(
    "accepts the diagnosis %s",
    (primaryDiagnosis) => {
      expect(issues({ primaryDiagnosis }).primaryDiagnosis).toBeUndefined();
    },
  );

  it.each(["50.9", "I5", "I50.12345", "heart failure", "IC0.1"])(
    "refuses the diagnosis %s",
    (primaryDiagnosis) => {
      expect(issues({ primaryDiagnosis }).primaryDiagnosis).toBe(
        openCaseMessages.diagnosisFormat,
      );
    },
  );

  it("accepts a discharge from today back to 365 days ago", () => {
    expect(
      issues({ dischargeDate: "2026-12-03" }).dischargeDate,
    ).toBeUndefined();
    expect(
      issues({ dischargeDate: "2025-12-03" }).dischargeDate,
    ).toBeUndefined();
  });

  it("refuses a discharge in the future or more than 365 days ago", () => {
    expect(issues({ dischargeDate: "2026-12-04" }).dischargeDate).toBe(
      openCaseMessages.dischargeDateFuture,
    );
    expect(issues({ dischargeDate: "2025-12-02" }).dischargeDate).toBe(
      openCaseMessages.dischargeDateTooOld,
    );
  });
});

describe("helpers", () => {
  it("adds the dot to an undotted diagnosis code", () => {
    expect(normalizeDiagnosisCode(" j441 ")).toBe("J44.1");
    expect(normalizeDiagnosisCode("J44")).toBe("J44");
    expect(normalizeDiagnosisCode("I50.9")).toBe("I50.9");
  });

  it("writes a local date as yyyy-MM-dd", () => {
    expect(toIsoDate(new Date(2026, 0, 5))).toBe("2026-01-05");
  });
});
