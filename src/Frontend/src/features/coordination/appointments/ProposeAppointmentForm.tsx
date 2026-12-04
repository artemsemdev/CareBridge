import { zodResolver } from "@hookform/resolvers/zod";
import { CircleAlertIcon } from "lucide-react";
import { useId, useState } from "react";
import { useForm } from "react-hook-form";
import {
  appointmentTypeLabels,
  appointmentTypes,
} from "@/features/coordination/appointments/appointment-rules";
import {
  emptyProposeAppointmentForm,
  maxDurationMinutes,
  maxLocationLength,
  minDurationMinutes,
  proposeAppointmentFields,
  proposeAppointmentSchema,
  scheduledAtBounds,
} from "@/features/coordination/appointments/propose-appointment-schema";
import type {
  ProposeAppointmentFormOutput,
  ProposeAppointmentFormValues,
} from "@/features/coordination/appointments/propose-appointment-schema";
import { fieldIds } from "@/features/coordination/components/field-ids";
import { FieldMessages } from "@/features/coordination/components/FieldMessages";
import { toFormErrors } from "@/shared/api";
import { Alert, AlertDescription, AlertTitle } from "@/shared/ui/alert";
import { Button } from "@/shared/ui/button";
import { Input } from "@/shared/ui/input";
import { Label } from "@/shared/ui/label";
import { NativeSelect, NativeSelectOption } from "@/shared/ui/native-select";

/** A care-plan milestone the appointment can fulfil. */
export interface MilestoneOption {
  id: string;
  title: string;
}

export interface ProposeAppointmentFormProps {
  /** The case's open milestones (pending or due), or none when the case has no plan. */
  milestones: readonly MilestoneOption[];
  /** Sends the proposal. It rejects with the API's error, whose field errors land on their fields. */
  onSubmit: (appointment: ProposeAppointmentFormOutput) => Promise<void>;
  onCancel?: () => void;
  /** The time the start defaults to and is checked against. Default: now (stories and tests fix it). */
  now?: Date;
}

/**
 * Proposes an appointment for the case (`coordination.write`): its type, start (UTC), duration, location and,
 * optionally, the care-plan milestone it fulfils (completing the appointment completes the milestone). React Hook Form
 * with `propose-appointment-schema.ts`, checked on blur and on submit; every control has a visible label, its hint and
 * error are its description, and a failed submit focuses the first wrong field.
 */
export function ProposeAppointmentForm({
  milestones,
  onSubmit,
  onCancel,
  now = new Date(),
}: ProposeAppointmentFormProps) {
  const id = useId();
  const form = useForm<
    ProposeAppointmentFormValues,
    unknown,
    ProposeAppointmentFormOutput
  >({
    resolver: zodResolver(proposeAppointmentSchema(now)),
    defaultValues: emptyProposeAppointmentForm(now),
    mode: "onTouched",
  });
  const { errors, isSubmitting } = form.formState;
  const [formErrors, setFormErrors] = useState<string[]>([]);
  const bounds = scheduledAtBounds(now);

  const submit = form.handleSubmit(async (appointment) => {
    setFormErrors([]);
    try {
      await onSubmit(appointment);
    } catch (error) {
      const { fieldErrors, formErrors: messages } = toFormErrors(error, {
        fields: proposeAppointmentFields,
      });
      proposeAppointmentFields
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

  const type = fieldIds(id, "type", errors.type?.message);
  const start = fieldIds(id, "scheduledAt", errors.scheduledAt?.message);
  const duration = fieldIds(
    id,
    "durationMinutes",
    errors.durationMinutes?.message,
  );
  const location = fieldIds(id, "location", errors.location?.message);
  const milestone = fieldIds(id, "milestoneId", errors.milestoneId?.message);

  return (
    <form
      noValidate
      aria-label="Propose an appointment"
      className="flex flex-col gap-5"
      onSubmit={(event) => {
        void submit(event);
      }}
    >
      <div className="flex flex-col gap-1.5">
        <Label htmlFor={type.id}>Type</Label>
        <NativeSelect
          id={type.id}
          className="w-full"
          aria-invalid={errors.type !== undefined || undefined}
          aria-describedby={type.describedBy}
          {...form.register("type")}
        >
          {appointmentTypes.map((value) => (
            <NativeSelectOption key={value} value={value}>
              {appointmentTypeLabels[value]}
            </NativeSelectOption>
          ))}
        </NativeSelect>
        <FieldMessages
          ids={type}
          error={errors.type?.message}
          hint="A follow-up, a lab draw or a specialist."
        />
      </div>

      <div className="flex flex-wrap gap-4">
        <div className="flex flex-col gap-1.5">
          <Label htmlFor={start.id}>Starts at (UTC)</Label>
          <Input
            id={start.id}
            type="datetime-local"
            min={bounds.min}
            max={bounds.max}
            className="w-56"
            aria-invalid={errors.scheduledAt !== undefined || undefined}
            aria-describedby={start.describedBy}
            {...form.register("scheduledAt")}
          />
          <FieldMessages
            ids={start}
            error={errors.scheduledAt?.message}
            hint="In the future, up to a year ahead."
          />
        </div>
        <div className="flex flex-col gap-1.5">
          <Label htmlFor={duration.id}>Duration (minutes)</Label>
          <Input
            id={duration.id}
            inputMode="numeric"
            autoComplete="off"
            className="w-28"
            aria-invalid={errors.durationMinutes !== undefined || undefined}
            aria-describedby={duration.describedBy}
            {...form.register("durationMinutes")}
          />
          <FieldMessages
            ids={duration}
            error={errors.durationMinutes?.message}
            hint={`${String(minDurationMinutes)} to ${String(maxDurationMinutes)}.`}
          />
        </div>
      </div>

      <div className="flex flex-col gap-1.5">
        <Label htmlFor={location.id}>Location (optional)</Label>
        <Input
          id={location.id}
          autoComplete="off"
          aria-invalid={errors.location !== undefined || undefined}
          aria-describedby={location.describedBy}
          {...form.register("location")}
        />
        <FieldMessages
          ids={location}
          error={errors.location?.message}
          hint={`A clinic and room, or "Telehealth"; at most ${String(maxLocationLength)} characters. No clinical detail.`}
        />
      </div>

      <div className="flex flex-col gap-1.5">
        <Label htmlFor={milestone.id}>Care-plan milestone (optional)</Label>
        <NativeSelect
          id={milestone.id}
          className="w-full"
          disabled={milestones.length === 0}
          aria-invalid={errors.milestoneId !== undefined || undefined}
          aria-describedby={milestone.describedBy}
          {...form.register("milestoneId")}
        >
          <NativeSelectOption value="">None</NativeSelectOption>
          {milestones.map((option) => (
            <NativeSelectOption key={option.id} value={option.id}>
              {option.title}
            </NativeSelectOption>
          ))}
        </NativeSelect>
        <FieldMessages
          ids={milestone}
          error={errors.milestoneId?.message}
          hint={
            milestones.length === 0
              ? "The case has no open milestones."
              : "Completing the appointment completes this milestone."
          }
        />
      </div>

      {formErrors.length > 0 && (
        <Alert variant="destructive">
          <CircleAlertIcon aria-hidden="true" />
          <AlertTitle>The appointment was not proposed</AlertTitle>
          <AlertDescription>
            {formErrors.map((message) => (
              <p key={message}>{message}</p>
            ))}
          </AlertDescription>
        </Alert>
      )}

      <div className="flex gap-2">
        <Button type="submit" disabled={isSubmitting}>
          {isSubmitting ? "Proposing…" : "Propose appointment"}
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
