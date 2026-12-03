import {
  severityLabels,
  severityTones,
} from "@/features/monitoring/components/grading";
import type { ReadingGrade } from "@/features/monitoring/components/grading";
import { StatusBadge } from "@/shared/ui/status-badge";

interface ReadingGradeLabelProps {
  /** The reading's grade, or `null` for a normal reading. */
  grade: ReadingGrade | null;
  /** The type has threshold bands: without them a reading is not graded rather than normal. */
  graded: boolean;
}

/**
 * A reading's grade in words: an abnormal reading's severity as a badge (colour, icon and label) and its band's title
 * ("High · High heart rate"); a normal one says "Normal", and one of a type without bands "Not graded".
 */
export function ReadingGradeLabel({ grade, graded }: ReadingGradeLabelProps) {
  if (grade === null) {
    return (
      <span className="text-muted-foreground">
        {graded ? "Normal" : "Not graded"}
      </span>
    );
  }
  return (
    <span className="inline-flex flex-wrap items-center gap-x-2 gap-y-1">
      <StatusBadge tone={severityTones[grade.severity]}>
        {severityLabels[grade.severity]}
      </StatusBadge>
      <span>{grade.band.title}</span>
    </span>
  );
}
