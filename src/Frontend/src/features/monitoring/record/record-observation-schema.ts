import * as z from "zod/mini";
import {
  formatValue,
  toNumber,
} from "@/features/monitoring/components/grading";
import {
  parseUtcInputValue,
  toUtcInputValue,
} from "@/features/monitoring/components/format";
import type {
  ObservationTypeResponse,
  RecordObservationRequest,
} from "@/shared/api/generated/monitoring";

/**
 * The client-side rules of the record-observation form (`POST /v1/observations`, `RecordObservationRequest`).
 *
 * Where they come from: the type's unit and plausible range come from the catalog (`GET /v1/observation-types`), never
 * from a copy here; the rest are the domain's rules as the monitoring README's "The rules of a reading" states them
 * (`Measurement.Create`, `EffectiveTime.Create`): at most 2 decimal places, an effective time at most 5 minutes ahead
 * of the clock and at most 365 days old. The messages are the domain's, so a field reads the same whether the browser
 * or the API refused it. The API checks again, and its field errors land on the same fields.
 *
 * The unit is not a field: it is the type's UCUM unit, shown next to the value and sent as is, because the API refuses
 * any other spelling (`mmHg`, `bpm`).
 */

/** The fields of the form. They are `RecordObservationRequest`'s properties, which the API's field errors name. */
export const recordObservationFields = [
  "code",
  "value",
  "effectiveAt",
] as const satisfies readonly (keyof RecordObservationRequest)[];

export type RecordObservationField = (typeof recordObservationFields)[number];

/** `Measurement.MaxDecimalPlaces`: the column is `numeric(6,2)`. */
export const maxDecimalPlaces = 2;

/** `EffectiveTime.ClockSkew`: how far ahead of the server's clock a reading may be, in minutes. */
export const clockSkewMinutes = 5;

/** `EffectiveTime.MaxAgeInDays`: the oldest reading the API accepts, in days before now. */
export const maxReadingAgeInDays = 365;

const minute = 60 * 1000;
const day = 24 * 60 * minute;

export const recordObservationMessages = {
  codeRequired: "Choose what was measured.",
  valueRequired: "A value is required.",
  valueNotNumber: "A value is a number, such as 72 or 37.5.",
  valueDecimals: `A value has at most ${String(maxDecimalPlaces)} decimal places.`,
  valueImplausible: (type: ObservationTypeResponse) =>
    `The value is not a plausible ${type.display}: it must be from ${formatValue(toNumber(type.plausibleRange.minimum))} to ${formatValue(toNumber(type.plausibleRange.maximum))} ${type.unit}.`,
  effectiveAtRequired: "When the reading was taken is required.",
  effectiveAtFuture: `The effective time cannot be in the future (a device clock may be at most ${String(clockSkewMinutes)} minutes ahead).`,
  effectiveAtTooOld: `The effective time cannot be more than ${String(maxReadingAgeInDays)} days ago.`,
} as const;

/** A decimal number as a person types it: digits, an optional minus and an optional decimal point. */
const numberPattern = /^-?\d+(\.\d+)?$/;

/** The latest and earliest effective time the API accepts at `now`, as `datetime-local` values in UTC. */
export function effectiveAtBounds(now: Date): { min: string; max: string } {
  return {
    min: toUtcInputValue(new Date(now.getTime() - maxReadingAgeInDays * day)),
    max: toUtcInputValue(new Date(now.getTime() + clockSkewMinutes * minute)),
  };
}

/**
 * The form's schema for the catalog `types` at `now`. The input is what the form holds (three strings); the output is
 * what the form submits: the code, the value as a number and the effective time in ISO 8601 (UTC).
 */
export function recordObservationSchema(
  types: readonly ObservationTypeResponse[],
  now: Date,
) {
  return z.pipe(
    z
      .object({ code: z.string(), value: z.string(), effectiveAt: z.string() })
      .check(
        z.superRefine((form, context) => {
          const type = types.find((candidate) => candidate.code === form.code);
          const issue = (path: RecordObservationField, message: string) => {
            context.addIssue({ code: "custom", path: [path], message });
          };
          if (type === undefined) {
            issue("code", recordObservationMessages.codeRequired);
          }
          const valueMessage = checkValue(form.value.trim(), type);
          if (valueMessage !== undefined) {
            issue("value", valueMessage);
          }
          const timeMessage = checkEffectiveAt(form.effectiveAt, now);
          if (timeMessage !== undefined) {
            issue("effectiveAt", timeMessage);
          }
        }),
      ),
    z.transform((form) => ({
      code: form.code,
      value: Number(form.value.trim()),
      effectiveAt: new Date(parseUtcInputValue(form.effectiveAt)).toISOString(),
    })),
  );
}

function checkValue(
  value: string,
  type: ObservationTypeResponse | undefined,
): string | undefined {
  if (value === "") {
    return recordObservationMessages.valueRequired;
  }
  if (!numberPattern.test(value)) {
    return recordObservationMessages.valueNotNumber;
  }
  if ((value.split(".")[1]?.length ?? 0) > maxDecimalPlaces) {
    return recordObservationMessages.valueDecimals;
  }
  if (type === undefined) {
    return undefined;
  }
  const number = Number(value);
  return number < toNumber(type.plausibleRange.minimum) ||
    number > toNumber(type.plausibleRange.maximum)
    ? recordObservationMessages.valueImplausible(type)
    : undefined;
}

function checkEffectiveAt(value: string, now: Date): string | undefined {
  if (value === "") {
    return recordObservationMessages.effectiveAtRequired;
  }
  const time = parseUtcInputValue(value);
  if (Number.isNaN(time)) {
    return recordObservationMessages.effectiveAtRequired;
  }
  if (time > now.getTime() + clockSkewMinutes * minute) {
    return recordObservationMessages.effectiveAtFuture;
  }
  return time < now.getTime() - maxReadingAgeInDays * day
    ? recordObservationMessages.effectiveAtTooOld
    : undefined;
}

/** What the form holds. */
export type RecordObservationFormValues = z.input<
  ReturnType<typeof recordObservationSchema>
>;

/** What the form submits: the parts of `RecordObservationRequest` the user chooses. */
export type RecordObservationFormOutput = z.output<
  ReturnType<typeof recordObservationSchema>
>;

/** An empty form at `now`: no type, no value, taken now (to the minute, in UTC). */
export function emptyRecordObservationForm(
  now: Date,
): RecordObservationFormValues {
  return { code: "", value: "", effectiveAt: toUtcInputValue(now) };
}
