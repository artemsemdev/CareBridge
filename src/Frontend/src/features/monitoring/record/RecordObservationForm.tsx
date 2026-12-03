import { zodResolver } from "@hookform/resolvers/zod";
import { CircleAlertIcon } from "lucide-react";
import { useId, useState } from "react";
import { useForm, useWatch } from "react-hook-form";
import {
  formatValue,
  toNumber,
} from "@/features/monitoring/components/grading";
import { fieldIds } from "@/features/monitoring/record/field-ids";
import { FieldMessages } from "@/features/monitoring/record/FieldMessages";
import {
  effectiveAtBounds,
  emptyRecordObservationForm,
  recordObservationFields,
  recordObservationSchema,
} from "@/features/monitoring/record/record-observation-schema";
import type {
  RecordObservationFormOutput,
  RecordObservationFormValues,
} from "@/features/monitoring/record/record-observation-schema";
import { toFormErrors } from "@/shared/api";
import type { ObservationTypeResponse } from "@/shared/api/generated/monitoring";
import { Alert, AlertDescription, AlertTitle } from "@/shared/ui/alert";
import { Button } from "@/shared/ui/button";
import { Input } from "@/shared/ui/input";
import {
  InputGroup,
  InputGroupAddon,
  InputGroupInput,
} from "@/shared/ui/input-group";
import { Label } from "@/shared/ui/label";
import { NativeSelect, NativeSelectOption } from "@/shared/ui/native-select";

interface RecordObservationFormProps {
  /** The observation catalog: the types to choose from, with their units and plausible ranges. */
  types: readonly ObservationTypeResponse[];
  /**
   * Sends the reading. It rejects with the API's error, whose field errors are shown on the fields they name; any
   * other error is shown above the button. On success the form clears for the next reading.
   */
  onSubmit: (reading: RecordObservationFormOutput) => Promise<void>;
  /** The time the effective time defaults to and is checked against. Default: now (stories and tests fix it). */
  now?: Date;
}

/**
 * The record-observation form: what was measured (the catalog's types), the value in the type's UCUM unit, and when
 * it was taken (now by default, in UTC). React Hook Form with the Zod schema of `record-observation-schema.ts`: each
 * field is checked when it loses focus and on submit, and the API's field errors land on the same fields. The unit is
 * fixed by the type and shown next to the value and in its hint, with the plausible range. Every control has a
 * visible label, its hint and error are its accessible description, and a failed submit focuses the first wrong field.
 */
export function RecordObservationForm({
  types,
  onSubmit,
  now = new Date(),
}: RecordObservationFormProps) {
  const id = useId();
  const form = useForm<
    RecordObservationFormValues,
    unknown,
    RecordObservationFormOutput
  >({
    resolver: zodResolver(recordObservationSchema(types, now)),
    defaultValues: emptyRecordObservationForm(now),
    mode: "onTouched",
  });
  const { errors, isSubmitting } = form.formState;
  const [formErrors, setFormErrors] = useState<string[]>([]);
  const code = useWatch({ control: form.control, name: "code" });
  const type = types.find((candidate) => candidate.code === code);
  const bounds = effectiveAtBounds(now);

  const submit = form.handleSubmit(async (reading) => {
    setFormErrors([]);
    try {
      await onSubmit(reading);
      form.reset(emptyRecordObservationForm(new Date()));
    } catch (error) {
      const { fieldErrors, formErrors: messages } = toFormErrors(error, {
        fields: recordObservationFields,
      });
      recordObservationFields
        .filter((field) => fieldErrors[field] !== undefined)
        .forEach((field, index) => {
          form.setError(
            field,
            { type: "server", message: fieldErrors[field] },
            { shouldFocus: index === 0 },
          );
        });
      setFormErrors(messages);
    }
  });

  const codeField = fieldIds(id, "code", errors.code?.message);
  const valueField = fieldIds(id, "value", errors.value?.message);
  const timeField = fieldIds(id, "effectiveAt", errors.effectiveAt?.message);

  return (
    <form
      noValidate
      aria-label="Record a reading"
      className="flex flex-col gap-5"
      onSubmit={(event) => {
        void submit(event);
      }}
    >
      <div className="flex flex-col gap-1.5">
        <Label htmlFor={codeField.id}>Measurement</Label>
        <NativeSelect
          id={codeField.id}
          className="w-full"
          aria-invalid={errors.code !== undefined || undefined}
          aria-describedby={codeField.describedBy}
          {...form.register("code", {
            onChange: () => {
              // The plausible range follows the type: check the value again once it has been checked.
              if (form.getFieldState("value").isTouched) {
                void form.trigger("value");
              }
            },
          })}
        >
          <NativeSelectOption value="">Choose a type</NativeSelectOption>
          {types.map((option) => (
            <NativeSelectOption key={option.code} value={option.code}>
              {option.display}
            </NativeSelectOption>
          ))}
        </NativeSelect>
        <FieldMessages
          ids={codeField}
          error={errors.code?.message}
          hint="The LOINC-coded types monitoring records."
        />
      </div>

      <div className="flex flex-col gap-1.5">
        <Label htmlFor={valueField.id}>Value</Label>
        <InputGroup>
          <InputGroupInput
            id={valueField.id}
            inputMode="decimal"
            autoComplete="off"
            aria-invalid={errors.value !== undefined || undefined}
            aria-describedby={valueField.describedBy}
            {...form.register("value")}
          />
          {type !== undefined && (
            <InputGroupAddon align="inline-end" aria-hidden="true">
              {type.unit}
            </InputGroupAddon>
          )}
        </InputGroup>
        <FieldMessages
          ids={valueField}
          error={errors.value?.message}
          hint={
            type === undefined
              ? "Choose the measurement first: its unit and plausible range follow."
              : `In ${type.unit} (UCUM), from ${formatValue(toNumber(type.plausibleRange.minimum))} to ${formatValue(toNumber(type.plausibleRange.maximum))}, with at most 2 decimal places.`
          }
        />
      </div>

      <div className="flex flex-col gap-1.5">
        <Label htmlFor={timeField.id}>Taken at (UTC)</Label>
        <Input
          id={timeField.id}
          type="datetime-local"
          min={bounds.min}
          max={bounds.max}
          className="w-56"
          aria-invalid={errors.effectiveAt !== undefined || undefined}
          aria-describedby={timeField.describedBy}
          {...form.register("effectiveAt")}
        />
        <FieldMessages
          ids={timeField}
          error={errors.effectiveAt?.message}
          hint="Now, or when the reading was taken: up to 365 days ago."
        />
      </div>

      {formErrors.length > 0 && (
        <Alert variant="destructive">
          <CircleAlertIcon aria-hidden="true" />
          <AlertTitle>The reading was not recorded</AlertTitle>
          <AlertDescription>
            {formErrors.map((message) => (
              <p key={message}>{message}</p>
            ))}
          </AlertDescription>
        </Alert>
      )}

      <Button type="submit" className="self-start" disabled={isSubmitting}>
        {isSubmitting ? "Recording…" : "Record reading"}
      </Button>
    </form>
  );
}
