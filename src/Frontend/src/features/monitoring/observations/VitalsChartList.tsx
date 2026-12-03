import { ActivityIcon, InfoIcon } from "lucide-react";
import type { CaseObservations } from "@/features/monitoring/api/observations";
import {
  maxObservationPages,
  observationPageSize,
} from "@/features/monitoring/api/observations";
import { VitalsChart } from "@/features/monitoring/observations/VitalsChart";
import type {
  ObservationResponse,
  ObservationTypeResponse,
} from "@/shared/api/generated/monitoring";
import { EmptyState } from "@/shared/states/EmptyState";
import { Alert, AlertDescription } from "@/shared/ui/alert";

interface VitalsChartListProps {
  /** The observation catalog, in its order. */
  types: ObservationTypeResponse[];
  observations: CaseObservations;
  /** The range in words: "7 days". */
  rangeLabel: string;
  /** True while the readings refetch (after a new reading): marks the charts busy for assistive technology. */
  busy?: boolean;
}

/**
 * One chart per observation type that has readings in the window, in the catalog's order (heart rate, blood pressure,
 * SpO2, weight, glucose, temperature), or an empty state. A type the catalog does not list is left out.
 */
export function VitalsChartList({
  types,
  observations,
  rangeLabel,
  busy = false,
}: VitalsChartListProps) {
  const byCode = new Map<string, ObservationResponse[]>();
  for (const reading of observations.items) {
    byCode.set(reading.code, [...(byCode.get(reading.code) ?? []), reading]);
  }
  const charted = types.flatMap((type) => {
    const readings = byCode.get(type.code);
    return readings === undefined ? [] : [{ type, readings }];
  });

  if (charted.length === 0) {
    return (
      <EmptyState
        icon={ActivityIcon}
        headingLevel={3}
        title={`No readings in the last ${rangeLabel}`}
        description="Readings from the patient's devices and the ones the care team records appear here as charts."
      />
    );
  }

  return (
    <div aria-busy={busy || undefined} className="flex flex-col gap-4">
      {!observations.complete && (
        <Alert role="status">
          <InfoIcon aria-hidden="true" />
          <AlertDescription>
            The charts show the latest{" "}
            {(maxObservationPages * observationPageSize).toLocaleString(
              "en-GB",
            )}{" "}
            readings of the last {rangeLabel}. Choose a shorter range to see
            every reading.
          </AlertDescription>
        </Alert>
      )}
      {charted.map(({ type, readings }) => (
        <VitalsChart
          key={type.code}
          type={type}
          readings={readings}
          from={observations.from}
          to={observations.to}
          rangeLabel={rangeLabel}
        />
      ))}
    </div>
  );
}
