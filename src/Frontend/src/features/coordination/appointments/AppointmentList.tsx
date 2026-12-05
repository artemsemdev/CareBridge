import { cn } from "cn";
import {
  CalendarCheckIcon,
  CalendarClockIcon,
  CalendarIcon,
  CalendarXIcon,
  CircleAlertIcon,
  FlagIcon,
  MapPinIcon,
} from "lucide-react";
import type { AppointmentAction } from "@/features/coordination/api/appointments";
import {
  appointmentActionLabels,
  appointmentAttention,
  appointmentName,
  appointmentStatusLabels,
  appointmentTypeLabels,
  availableAppointmentActions,
  blockedAppointmentAction,
  relativeStart,
} from "@/features/coordination/appointments/appointment-rules";
import { formatUtcTime } from "@/features/coordination/components/format";
import type {
  AppointmentResponse,
  AppointmentStatus,
} from "@/shared/api/generated/coordination";
import { EmptyState } from "@/shared/states/EmptyState";
import { Badge } from "@/shared/ui/badge";
import { Button } from "@/shared/ui/button";
import { StatusBadge } from "@/shared/ui/status-badge";

const statusIcons: Record<AppointmentStatus, typeof CalendarIcon> = {
  proposed: CalendarIcon,
  booked: CalendarClockIcon,
  completed: CalendarCheckIcon,
  canceled: CalendarXIcon,
  noShow: CalendarXIcon,
};

export interface AppointmentListProps {
  /** The case's appointments, in start order (the API's). */
  appointments: readonly AppointmentResponse[];
  /** The time the relative starts and the blocked actions are counted from. */
  now: number;
  /** The care-plan milestones by id, for their titles. */
  milestoneTitles: ReadonlyMap<string, string>;
  /** `coordination.write`: the actions are offered. Without it the list is read-only. */
  canWrite: boolean;
  /** The appointments with a change running: their buttons are disabled. */
  pending?: ReadonlySet<string>;
  onAction: (
    appointment: AppointmentResponse,
    action: AppointmentAction,
  ) => void;
}

/**
 * A case's appointments in start order, each with its type, status, start (UTC and relative), duration, location and
 * milestone. A missed one says so in words with an icon, never colour alone: booked and overdue (nobody completed it
 * within the grace period), a no-show, or a proposal whose start passed. With `coordination.write` each offers the
 * actions its status allows; one the clock blocks says why instead.
 */
export function AppointmentList({
  appointments,
  now,
  milestoneTitles,
  canWrite,
  pending,
  onAction,
}: AppointmentListProps) {
  if (appointments.length === 0) {
    return (
      <EmptyState
        icon={CalendarIcon}
        headingLevel={3}
        title="No appointments"
        description="Appointments proposed for this case appear here, in start order."
      />
    );
  }
  return (
    <ul className="flex flex-col divide-y rounded-lg border">
      {appointments.map((appointment) => {
        const StatusIcon = statusIcons[appointment.status];
        const attention = appointmentAttention(appointment, now);
        const milestone =
          appointment.milestoneId === null
            ? undefined
            : (milestoneTitles.get(appointment.milestoneId) ?? "A milestone");
        const name = appointmentName(appointment);
        const actions = canWrite
          ? availableAppointmentActions(appointment)
          : [];
        const running = pending?.has(appointment.id) ?? false;
        return (
          <li
            key={appointment.id}
            data-appointment-id={appointment.id}
            data-attention={attention?.kind}
            className={cn(
              "flex flex-col gap-2 border-l-4 p-4",
              attention === undefined
                ? "border-l-transparent"
                : "border-l-status-critical",
            )}
          >
            <div className="flex flex-wrap items-center gap-2">
              <h3 className="font-medium">
                {appointmentTypeLabels[appointment.type]}
              </h3>
              <Badge variant="outline">
                <StatusIcon aria-hidden="true" />
                {appointmentStatusLabels[appointment.status]}
              </Badge>
              {/* The attention text wraps in a 320 px window (WCAG 1.4.10, reflow) instead of sticking out. */}
              {attention !== undefined && (
                <StatusBadge
                  tone="critical"
                  className="h-auto min-h-5 whitespace-normal"
                >
                  <span className="sr-only">Needs attention: </span>
                  {attention.text}
                </StatusBadge>
              )}
            </div>
            <p className="text-sm">
              <time dateTime={appointment.scheduledAt}>
                {formatUtcTime(appointment.scheduledAt)}
              </time>{" "}
              <span className="text-muted-foreground">
                ({relativeStart(appointment.scheduledAt, now)},{" "}
                {String(appointment.durationMinutes)} min)
              </span>
            </p>
            <div className="flex flex-wrap gap-x-4 gap-y-1 text-sm text-muted-foreground">
              <span className="inline-flex items-center gap-1">
                <MapPinIcon aria-hidden="true" className="size-4" />
                {appointment.location === ""
                  ? "No location yet"
                  : appointment.location}
              </span>
              {milestone !== undefined && (
                <span className="inline-flex items-center gap-1">
                  <FlagIcon aria-hidden="true" className="size-4" />
                  Fulfils: {milestone}
                </span>
              )}
            </div>
            {actions.length > 0 && (
              <div className="flex flex-wrap items-center gap-2">
                {actions.map((action) => {
                  const blocked = blockedAppointmentAction(
                    appointment,
                    action,
                    now,
                  );
                  return blocked === undefined ? (
                    <Button
                      key={action}
                      size="sm"
                      variant={
                        action === "cancel" || action === "markNoShow"
                          ? "outline"
                          : "default"
                      }
                      disabled={running}
                      aria-label={`${appointmentActionLabels[action]}: ${name}`}
                      onClick={() => {
                        onAction(appointment, action);
                      }}
                    >
                      {appointmentActionLabels[action]}
                    </Button>
                  ) : action === "book" ? (
                    <p
                      key={action}
                      className="inline-flex items-center gap-1 text-sm text-muted-foreground"
                    >
                      <CircleAlertIcon aria-hidden="true" className="size-4" />
                      {blocked}
                    </p>
                  ) : null;
                })}
              </div>
            )}
          </li>
        );
      })}
    </ul>
  );
}
