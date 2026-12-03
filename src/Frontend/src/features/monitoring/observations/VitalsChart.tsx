import { TableIcon } from "lucide-react";
import { useId, useState } from "react";
import {
  gradeReadings,
  summarizeReadings,
} from "@/features/monitoring/components/grading";
import { ChartLegend } from "@/features/monitoring/observations/ChartLegend";
import { describeChart } from "@/features/monitoring/observations/chart-summary";
import { ReadingsTable } from "@/features/monitoring/observations/ReadingsTable";
import { VitalsChartSvg } from "@/features/monitoring/observations/VitalsChartSvg";
import type {
  ObservationResponse,
  ObservationTypeResponse,
} from "@/shared/api/generated/monitoring";
import { Button } from "@/shared/ui/button";

interface VitalsChartProps {
  type: ObservationTypeResponse;
  /** The type's readings in the window, newest first; at least one. */
  readings: ObservationResponse[];
  /** The window the time axis spans (ISO 8601). */
  from: string;
  to: string;
  /** The window in words, for the summary: "7 days". */
  rangeLabel: string;
  /** Opens with the table shown (stories). Default: the chart alone, with "Show table". */
  defaultShowTable?: boolean;
}

/**
 * The trend of one observation type, as a figure: its title and a text summary (the latest reading, the range of the
 * values, how many are abnormal), the chart on the type's threshold bands, its key, and the readings as a table behind
 * "Show table". The summary and the table are the chart's text alternatives (WCAG 1.1.1): the summary is the chart's
 * accessible description, and the table holds every reading with its grade in words, reachable with the keyboard.
 */
export function VitalsChart({
  type,
  readings,
  from,
  to,
  rangeLabel,
  defaultShowTable = false,
}: VitalsChartProps) {
  const id = useId();
  const titleId = `${id}-title`;
  const summaryId = `${id}-summary`;
  const tableId = `${id}-table`;
  const [showTable, setShowTable] = useState(defaultShowTable);
  const graded = gradeReadings(readings, type.thresholdRule);
  const summary = summarizeReadings(graded);

  return (
    <figure
      aria-labelledby={titleId}
      className="flex min-w-0 flex-col gap-3 rounded-xl border bg-card p-4 text-card-foreground"
    >
      <figcaption className="flex flex-col gap-1">
        <h3 id={titleId} className="font-medium">
          {type.display}{" "}
          <span className="font-normal text-muted-foreground">
            ({type.unit})
          </span>
        </h3>
        {summary !== undefined && (
          <p id={summaryId} className="text-sm text-muted-foreground">
            {describeChart(type, summary, rangeLabel)}
          </p>
        )}
      </figcaption>
      <VitalsChartSvg
        type={type}
        graded={graded}
        from={Date.parse(from)}
        to={Date.parse(to)}
        titleId={titleId}
        summaryId={summaryId}
      />
      <div className="flex flex-wrap items-center justify-between gap-3">
        <ChartLegend type={type} />
        <Button
          type="button"
          variant="outline"
          size="sm"
          aria-expanded={showTable}
          aria-controls={tableId}
          onClick={() => {
            setShowTable((shown) => !shown);
          }}
        >
          <TableIcon aria-hidden="true" />
          {showTable ? "Hide table" : "Show table"}{" "}
          <span className="sr-only">of {type.display} readings</span>
        </Button>
      </div>
      <div id={tableId} hidden={!showTable}>
        {showTable && (
          <ReadingsTable
            display={type.display}
            graded={graded}
            hasBands={type.thresholdRule !== null}
          />
        )}
      </div>
    </figure>
  );
}
