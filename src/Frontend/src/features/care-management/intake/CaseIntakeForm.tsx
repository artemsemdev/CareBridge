import { zodResolver } from "@hookform/resolvers/zod";
import { CircleAlertIcon } from "lucide-react";
import { useId, useState } from "react";
import type { ComponentProps } from "react";
import { useForm } from "react-hook-form";
import type { FieldError, UseFormRegisterReturn } from "react-hook-form";
import {
  emptyOpenCaseForm,
  maxDischargeAgeInDays,
  openCaseFields,
  openCaseSchema,
  toIsoDate,
} from "@/features/care-management/intake/open-case-schema";
import type {
  OpenCaseField,
  OpenCaseFormOutput,
  OpenCaseFormValues,
} from "@/features/care-management/intake/open-case-schema";
import { toFormErrors } from "@/shared/api";
import { Alert, AlertDescription, AlertTitle } from "@/shared/ui/alert";
import { Button } from "@/shared/ui/button";
import { Input } from "@/shared/ui/input";
import { Label } from "@/shared/ui/label";

interface CaseIntakeFormProps {
  /**
   * Sends the request. It rejects with the API's error, whose field errors (`ApiError.errors`) are shown on the
   * fields they name; any other error is shown above the buttons.
   */
  onSubmit: (request: OpenCaseFormOutput) => Promise<void>;
  /** Shows a Cancel button that calls it. */
  onCancel?: () => void;
  /** The date the discharge date is checked against. Default: today (stories and tests fix it). */
  today?: Date;
}

/**
 * The intake form (`POST /v1/cases`): the patient reference, the primary diagnosis and the discharge date. React Hook
 * Form with the Zod schema of `open-case-schema.ts`: each field is checked when it loses focus and on submit, with the
 * domain's own messages, and the API's field errors land on the same fields. Every input has a visible label, its
 * hint and its error are linked with `aria-describedby`, and a failed submit moves the focus to the first wrong field.
 */
export function CaseIntakeForm({
  onSubmit,
  onCancel,
  today = new Date(),
}: CaseIntakeFormProps) {
  const form = useForm<OpenCaseFormValues, unknown, OpenCaseFormOutput>({
    resolver: zodResolver(openCaseSchema(today)),
    defaultValues: emptyOpenCaseForm,
    mode: "onTouched",
  });
  const { errors, isSubmitting } = form.formState;
  const [formErrors, setFormErrors] = useState<string[]>([]);

  const submit = form.handleSubmit(async (request) => {
    setFormErrors([]);
    try {
      await onSubmit(request);
    } catch (error) {
      const { fieldErrors, formErrors: messages } = toFormErrors(error, {
        fields: openCaseFields,
      });
      const fields = openCaseFields.filter(
        (field) => fieldErrors[field] !== undefined,
      );
      fields.forEach((field, index) => {
        form.setError(
          field,
          { type: "server", message: fieldErrors[field] },
          { shouldFocus: index === 0 },
        );
      });
      setFormErrors(messages);
    }
  });

  return (
    <form
      noValidate
      aria-label="New case"
      className="flex flex-col gap-5"
      onSubmit={(event) => {
        void submit(event);
      }}
    >
      <Field
        label="Patient reference"
        hint="The synthetic reference: PT- and 6 to 10 digits, for example PT-000123."
        error={errors.patientRef}
        registration={form.register("patientRef")}
        inputProps={{ autoComplete: "off", spellCheck: false }}
      />
      <Field
        label="Primary diagnosis"
        hint="An ICD-10-CM code, for example I50.9. It selects the care plan."
        error={errors.primaryDiagnosis}
        registration={form.register("primaryDiagnosis")}
        inputProps={{ autoComplete: "off", spellCheck: false }}
      />
      <Field
        label="Discharge date"
        hint={`Today or up to ${String(maxDischargeAgeInDays)} days ago.`}
        error={errors.dischargeDate}
        registration={form.register("dischargeDate")}
        inputProps={{
          type: "date",
          max: toIsoDate(today),
          className: "w-44",
        }}
      />

      {formErrors.length > 0 && (
        <Alert variant="destructive">
          <CircleAlertIcon aria-hidden="true" />
          <AlertTitle>The case was not opened</AlertTitle>
          <AlertDescription>
            {formErrors.map((message) => (
              <p key={message}>{message}</p>
            ))}
          </AlertDescription>
        </Alert>
      )}

      <div className="flex flex-wrap gap-2">
        <Button type="submit" disabled={isSubmitting}>
          {isSubmitting ? "Opening case…" : "Open case"}
        </Button>
        {onCancel !== undefined && (
          <Button type="button" variant="outline" onClick={onCancel}>
            Cancel
          </Button>
        )}
      </div>
    </form>
  );
}

interface FieldProps {
  label: string;
  hint: string;
  error: FieldError | undefined;
  registration: UseFormRegisterReturn<OpenCaseField>;
  inputProps?: Omit<
    ComponentProps<"input">,
    | "name"
    | "onChange"
    | "onBlur"
    | "ref"
    | "id"
    | "aria-invalid"
    | "aria-describedby"
  >;
}

/** A labelled input with its hint and, once it is wrong, its error message; both are its accessible description. */
function Field({ label, hint, error, registration, inputProps }: FieldProps) {
  const id = useId();
  const hintId = `${id}-hint`;
  const errorId = `${id}-error`;
  return (
    <div className="flex flex-col gap-1.5">
      <Label htmlFor={id}>{label}</Label>
      <Input
        id={id}
        aria-invalid={error !== undefined || undefined}
        aria-describedby={error === undefined ? hintId : `${errorId} ${hintId}`}
        {...inputProps}
        {...registration}
      />
      {error?.message !== undefined && (
        <p id={errorId} className="text-sm font-medium text-destructive">
          {error.message}
        </p>
      )}
      <p id={hintId} className="text-sm text-muted-foreground">
        {hint}
      </p>
    </div>
  );
}
