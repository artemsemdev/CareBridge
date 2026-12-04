import { TableIcon } from "lucide-react";
import { useState } from "react";
import type { ReactNode } from "react";
import { Button } from "@/shared/ui/button";

interface ChartFigureProps {
  /** The ids the drawing points at: the title names it, the summary describes it. */
  titleId: string;
  summaryId: string;
  title: string;
  /** The chart in words (WCAG 1.1.1): the totals and what stands out, the chart's accessible description. */
  summary: ReactNode;
  /** The chart's headline figure, beside the title ("83 % on time"). */
  headline?: ReactNode;
  /** The drawing and its key; left out when there is nothing to draw, so the summary says so alone. */
  children?: ReactNode;
  /** The chart's numbers as a table, behind "Show table"; what "Show table of …" names ("alerts per day"). */
  table?: ReactNode;
  tableName: string;
  /** Opens with the table shown (stories). Default: the chart alone, with "Show table". */
  defaultShowTable?: boolean;
}

/**
 * A dashboard chart as a figure: its title, an optional headline figure and a text summary, the drawing and its key,
 * and the numbers as a table behind "Show table". The summary and the table are the chart's text alternatives: the
 * summary is the drawing's accessible description, and the table holds every number, reachable with the keyboard.
 */
export function ChartFigure({
  titleId,
  summaryId,
  title,
  summary,
  headline,
  children,
  table,
  tableName,
  defaultShowTable = false,
}: ChartFigureProps) {
  const [showTable, setShowTable] = useState(defaultShowTable);
  const tableId = `${titleId}-table`;
  return (
    <figure
      aria-labelledby={titleId}
      className="flex min-w-0 flex-col gap-3 rounded-xl border bg-card p-4 text-card-foreground"
    >
      <figcaption className="flex flex-col gap-1">
        <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
          <h3 id={titleId} className="font-medium">
            {title}
          </h3>
          {headline}
        </div>
        <p id={summaryId} className="text-sm text-muted-foreground">
          {summary}
        </p>
      </figcaption>
      {children}
      {table !== undefined && (
        <>
          <div>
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
              <span className="sr-only">of {tableName}</span>
            </Button>
          </div>
          <div id={tableId} hidden={!showTable} className="overflow-x-auto">
            {showTable && table}
          </div>
        </>
      )}
    </figure>
  );
}
