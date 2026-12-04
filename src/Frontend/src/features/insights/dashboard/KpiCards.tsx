import { Link } from "@tanstack/react-router";
import {
  ArrowRightIcon,
  CalendarClockIcon,
  ClipboardListIcon,
  FlagIcon,
  FolderHeartIcon,
  HeartPulseIcon,
  OctagonAlertIcon,
  SirenIcon,
} from "lucide-react";
import type { ReactNode } from "react";
import { plural, toCount } from "@/features/insights/charts/chart-data";
import { KpiCard } from "@/features/insights/dashboard/KpiCard";
import type { DashboardSummary } from "@/shared/api/generated/insights";

/** The screens a card may link to; a card links only to what the user may open (the screens' permissions). */
export interface KpiLinks {
  cases: boolean;
  alerts: boolean;
  tasks: boolean;
}

interface KpiCardsProps {
  summary: DashboardSummary;
  links: KpiLinks;
}

const linkClass =
  "inline-flex w-fit items-center gap-1 rounded-sm text-sm font-medium underline underline-offset-4 hover:no-underline focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none";

function LinkText({ children }: { children: ReactNode }) {
  return (
    <>
      {children}
      <ArrowRightIcon aria-hidden="true" className="size-3.5" />
    </>
  );
}

/** The statuses the dashboard counts as active cases: the case list filtered to them. */
const activeStatuses = "open,active,onHold";

/**
 * The dashboard's key figures (`GET dashboard`), one card each: active cases, open alerts (critical first, and the
 * escalated ones), overdue tasks, missed milestones, appointments in the next 7 days and the 30-day readmission risk
 * proxy. Each card links to the screen that lists what it counts, filtered, where such a screen exists.
 */
export function KpiCards({ summary, links }: KpiCardsProps) {
  const alerts = summary.openAlerts;
  const critical = toCount(alerts.critical);
  const escalated = toCount(alerts.escalated);
  const tasks = summary.tasks;
  return (
    <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-3">
      <KpiCard
        title="Active cases"
        icon={FolderHeartIcon}
        value={toCount(summary.activeCases)}
        description="Open, active or on hold."
      >
        {links.cases && (
          <Link
            to="/cases"
            search={{ status: activeStatuses }}
            className={linkClass}
          >
            <LinkText>View active cases</LinkText>
          </Link>
        )}
      </KpiCard>

      <KpiCard
        title="Open alerts"
        icon={SirenIcon}
        value={toCount(alerts.total)}
        description={`${String(toCount(alerts.high))} high, ${String(toCount(alerts.medium))} medium, ${String(toCount(alerts.low))} low; ${String(escalated)} escalated.`}
        urgent={critical > 0}
      >
        <p
          className={
            critical > 0
              ? "flex items-center gap-1.5 text-sm font-semibold text-status-critical"
              : "flex items-center gap-1.5 text-sm text-muted-foreground"
          }
        >
          <OctagonAlertIcon aria-hidden="true" className="size-4" />
          {critical > 0 ? `${String(critical)} critical` : "None critical"}
        </p>
        {links.alerts && (
          <div className="flex flex-wrap gap-x-4 gap-y-1">
            <Link
              to="/alerts"
              search={{ severity: "critical" }}
              className={linkClass}
            >
              <LinkText>View critical alerts</LinkText>
            </Link>
            <Link
              to="/alerts"
              search={{ escalated: true }}
              className={linkClass}
            >
              <LinkText>View escalated alerts</LinkText>
            </Link>
          </div>
        )}
      </KpiCard>

      <KpiCard
        title="Overdue tasks"
        icon={ClipboardListIcon}
        value={toCount(tasks.overdue)}
        description={`Past their due time, of ${plural(toCount(tasks.open), "open task")}; ${String(toCount(tasks.unassigned))} unassigned.`}
      >
        {links.tasks && (
          <div className="flex flex-wrap gap-x-4 gap-y-1">
            <Link
              to="/tasks"
              search={{ view: "overdue" }}
              className={linkClass}
            >
              <LinkText>View overdue tasks</LinkText>
            </Link>
            <Link
              to="/tasks"
              search={{ view: "unassigned" }}
              className={linkClass}
            >
              <LinkText>View unassigned tasks</LinkText>
            </Link>
          </div>
        )}
      </KpiCard>

      <KpiCard
        title="Missed milestones"
        icon={FlagIcon}
        value={toCount(summary.missedMilestones)}
        description="Care plan milestones that passed their due date without being completed or skipped."
      />

      <KpiCard
        title="Upcoming appointments"
        icon={CalendarClockIcon}
        value={toCount(summary.upcomingAppointments)}
        description="Booked in the next 7 days."
      />

      <ReadmissionRiskCard risk={summary.readmissionRisk} />
    </div>
  );
}

/**
 * The 30-day readmission risk proxy, said to be a proxy: a count over synthetic data by fixed rules (the insights
 * README, "Readmission risk proxy"), not a prediction and not clinical advice.
 */
function ReadmissionRiskCard({
  risk,
}: {
  risk: DashboardSummary["readmissionRisk"];
}) {
  const days = toCount(risk.windowDays);
  const inWindow = toCount(risk.casesInWindow);
  const atRisk = toCount(risk.atRiskCases);
  const readmitted = toCount(risk.readmittedCases);
  return (
    <KpiCard
      title={`Readmission risk (${String(days)}-day proxy)`}
      icon={HeartPulseIcon}
      value={
        inWindow === 0 ? "None" : `${String(atRisk)} of ${String(inWindow)}`
      }
      description={`${
        inWindow === 0
          ? `No active case was discharged in the last ${String(days)} days`
          : `Active cases discharged in the last ${String(days)} days that show a warning sign`
      }; ${String(readmitted)} readmitted within ${String(days)} days of discharge.`}
    >
      <p className="text-xs text-muted-foreground">
        A proxy, not a prediction: a case counts as at risk when it has an open
        high or critical alert, a missed milestone or an appointment missed in
        the last {days} days. The data is synthetic; this is not clinical
        advice.
      </p>
    </KpiCard>
  );
}
