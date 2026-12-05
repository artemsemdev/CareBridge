import * as z from "zod/mini";
import type { OpenCaseRequest } from "@/shared/api/generated/care-management";

/**
 * The client-side rules of the intake form (`POST /v1/cases`, `OpenCaseRequest`).
 *
 * Where they come from: the OpenAPI document gives the fields, that all three are required and that the discharge
 * date is a `date`; the generated type (`OpenCaseRequest`) is the shape the form submits. The document has no
 * `pattern` or range for them: the formats are the domain's value objects (CareManagement.Domain/Cases: `PatientRef`,
 * `DiagnosisCode`, `DischargeDate`), which the API applies through `OpenCaseValidator` and which the document states
 * in each field's `description`. Nothing generates Zod from OpenAPI in this project (#53 generates types, clients
 * and MSW handlers), so the schema is written here with the same rules and messages as the domain, and
 * `open-case-schema.test.ts` keeps it in step with the document: the same fields and required list, the
 * descriptions' rules, the request example accepted.
 *
 * The client check is a convenience: the API validates again and its field errors are shown on the same fields.
 */

/**
 * The intake fields, in form order. They are `OpenCaseRequest`'s required properties, which the API's field errors
 * name.
 */
export const openCaseFields = [
  "patientRef",
  "primaryDiagnosis",
  "dischargeDate",
] as const satisfies readonly (keyof OpenCaseRequest)[];

/**
 * `OpenCaseRequest`'s optional properties that the form never offers or sends. `id` (#99) lets a client choose the new
 * case's id; the synthetic data generator opens its fixed demo cases with it. A case opened at intake always gets an
 * id the API generates.
 */
export const openCaseFieldsNotOffered = [
  "id",
] as const satisfies readonly (keyof OpenCaseRequest)[];

export type OpenCaseField = (typeof openCaseFields)[number];

/** `PatientRef`: `PT-` and 6 to 10 digits (trimmed, upper-cased). */
export const patientRefPattern = /^PT-\d{6,10}$/;

/** `DiagnosisCode`: ICD-10-CM shape, dotted (trimmed, upper-cased; `I509` becomes `I50.9`). */
export const diagnosisCodePattern = /^[A-Z]\d[\dAB](\.[\dA-Z]{1,4})?$/;

/** `DischargeDate.MaxAgeInDays`: the oldest discharge a new case accepts, in days before today. */
export const maxDischargeAgeInDays = 365;

/** The domain's messages (the API returns the same ones as field errors). */
export const openCaseMessages = {
  patientRefRequired: "A patient reference is required.",
  patientRefFormat: "A patient reference is PT- followed by 6 to 10 digits.",
  diagnosisRequired: "A diagnosis code is required.",
  diagnosisFormat: "A diagnosis code must be an ICD-10-CM code such as I50.9.",
  dischargeDateRequired: "A discharge date is required.",
  dischargeDateFuture: "The discharge date cannot be in the future.",
  dischargeDateTooOld: `The discharge date cannot be more than ${String(maxDischargeAgeInDays)} days ago.`,
} as const;

/** `PatientRef.Create`'s normalization. */
export function normalizePatientRef(value: string): string {
  return value.trim().toUpperCase();
}

/** `DiagnosisCode.Create`'s normalization: trimmed, upper-cased, and the dot after the third character added. */
export function normalizeDiagnosisCode(value: string): string {
  const code = value.trim().toUpperCase();
  return code.length > 3 && !code.includes(".")
    ? `${code.slice(0, 3)}.${code.slice(3)}`
    : code;
}

/** A local calendar date as `yyyy-MM-dd`. */
export function toIsoDate(date: Date): string {
  const year = String(date.getFullYear()).padStart(4, "0");
  const month = String(date.getMonth() + 1).padStart(2, "0");
  const day = String(date.getDate()).padStart(2, "0");
  return `${year}-${month}-${day}`;
}

/** The calendar date `days` before `date`. */
function daysBefore(date: Date, days: number): Date {
  const result = new Date(date);
  result.setDate(result.getDate() - days);
  return result;
}

/**
 * The intake schema for "today" (`DischargeDate` is relative to the current date, so the schema is made per check;
 * the form passes `new Date()`). The input is what the form holds (three strings, empty when not filled in); the
 * output is the `OpenCaseRequest` to send, normalized as the domain normalizes it.
 */
export function openCaseSchema(today: Date) {
  const latest = toIsoDate(today);
  const earliest = toIsoDate(daysBefore(today, maxDischargeAgeInDays));
  return z.object({
    patientRef: z
      .string()
      .check(
        z.overwrite(normalizePatientRef),
        z.minLength(1, openCaseMessages.patientRefRequired),
        z.regex(patientRefPattern, openCaseMessages.patientRefFormat),
      ),
    primaryDiagnosis: z
      .string()
      .check(
        z.overwrite(normalizeDiagnosisCode),
        z.minLength(1, openCaseMessages.diagnosisRequired),
        z.regex(diagnosisCodePattern, openCaseMessages.diagnosisFormat),
      ),
    dischargeDate: z.string().check(
      z.minLength(1, openCaseMessages.dischargeDateRequired),
      // An <input type="date"> holds yyyy-MM-dd or nothing; ISO dates compare as strings.
      z.refine((value) => value === "" || value <= latest, {
        error: openCaseMessages.dischargeDateFuture,
        abort: true,
      }),
      z.refine((value) => value === "" || value >= earliest, {
        error: openCaseMessages.dischargeDateTooOld,
      }),
    ),
  });
}

/** What the form holds. */
export type OpenCaseFormValues = z.input<ReturnType<typeof openCaseSchema>>;

/** What the form submits: the API's request body. */
export type OpenCaseFormOutput = z.output<ReturnType<typeof openCaseSchema>>;

export const emptyOpenCaseForm: OpenCaseFormValues = {
  patientRef: "",
  primaryDiagnosis: "",
  dischargeDate: "",
};
