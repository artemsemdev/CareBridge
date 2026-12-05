import { XIcon } from "lucide-react";
import { useEffect, useId, useLayoutEffect, useRef, useState } from "react";
import type { KeyboardEvent, ReactNode } from "react";
import { Button } from "@/shared/ui/button";
import { Popover, PopoverAnchor, PopoverContent } from "@/shared/ui/popover";

/** One step of a product tour. */
export interface TourStep {
  /** A stable id, for keys and tests. */
  id: string;
  /**
   * The element the step points at: the value of its `data-tour` attribute (`nav-cases`, `user-menu`, ...). A step
   * without one, or whose element is not on screen (the sidebar of a small screen is closed), shows in the middle.
   */
  target?: string;
  /** Where the step shows next to its element. Default: below. */
  side?: "top" | "right" | "bottom" | "left";
  title: string;
  body: ReactNode;
}

interface ProductTourProps {
  steps: readonly TourStep[];
  /** Ends the tour: Escape, the close button, or Finish on the last step. */
  onClose: () => void;
  /** The step to start at, for the stories. Default: the first. */
  initialStep?: number;
  /** The tour's name, read before each step's title. Default: "Product tour". */
  label?: string;
}

/** The attribute that highlights the element of the current step (index.css). */
export const tourActiveAttribute = "data-tour-active";

function findTarget(target: string | undefined): HTMLElement | null {
  if (target === undefined) {
    return null;
  }
  const element = document.querySelector<HTMLElement>(
    `[data-tour="${CSS.escape(target)}"]`,
  );
  // An element that is not rendered (display: none, a closed sheet) has no boxes.
  return element !== null && element.getClientRects().length > 0
    ? element
    : null;
}

/** A point a third of the way down the middle of the viewport, for steps without an element. */
const viewportCenter = {
  getBoundingClientRect: () =>
    new DOMRect(window.innerWidth / 2, window.innerHeight / 3, 0, 0),
};

/**
 * A small product tour (#100): one step at a time, in a non-modal dialog next to the element it explains, which is
 * outlined while the step shows. In-house rather than a library: it reuses the popover the app already ships (Radix UI
 * Popper, positioned and flipped by Floating UI) and needs nothing else.
 *
 * Keyboard: the focus moves into the step (its Next button); Tab moves between Back, Next and the close button; the
 * left and right arrow keys go back and forward; Escape ends the tour. A screen reader hears the dialog's name (the
 * step's title) and description (its text), and each new step through a polite live region. Clicks outside do not end
 * it, so the page stays usable while the tour is open. Render it only while the tour runs: each mount starts at
 * `initialStep`.
 */
export function ProductTour({
  steps,
  onClose,
  initialStep = 0,
  label = "Product tour",
}: ProductTourProps) {
  const [index, setIndex] = useState(() =>
    Math.min(Math.max(initialStep, 0), steps.length - 1),
  );
  const nextRef = useRef<HTMLButtonElement>(null);
  const titleId = useId();
  const bodyId = useId();
  const step = steps[index];
  // The tour opens over a rendered page, so the step's element, if it shows, is already there.
  const target = findTarget(step?.target);

  // Bring the step's element into view and outline it while the step shows.
  useLayoutEffect(() => {
    if (target === null) {
      return undefined;
    }
    target.setAttribute(tourActiveAttribute, "");
    target.scrollIntoView({ block: "nearest", inline: "nearest" });
    return () => {
      target.removeAttribute(tourActiveAttribute);
    };
  }, [target]);

  // A step that changes under the focus (Back to the first step disables Back) keeps the focus in the tour.
  useEffect(() => {
    const active = document.activeElement;
    if (
      active === null ||
      active === document.body ||
      (active instanceof HTMLButtonElement && active.disabled)
    ) {
      nextRef.current?.focus();
    }
  }, [index]);

  if (step === undefined) {
    return null;
  }

  const isFirst = index === 0;
  const isLast = index === steps.length - 1;
  const back = () => {
    if (!isFirst) {
      setIndex(index - 1);
    }
  };
  const next = () => {
    if (isLast) {
      onClose();
    } else {
      setIndex(index + 1);
    }
  };
  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if (event.key === "ArrowRight" && !isLast) {
      event.preventDefault();
      next();
    } else if (event.key === "ArrowLeft") {
      event.preventDefault();
      back();
    }
  };

  return (
    <Popover
      open
      modal={false}
      onOpenChange={(open) => {
        if (!open) {
          onClose();
        }
      }}
    >
      <PopoverAnchor virtualRef={{ current: target ?? viewportCenter }} />
      <PopoverContent
        side={target === null ? "bottom" : (step.side ?? "bottom")}
        align={target === null ? "center" : "start"}
        sideOffset={12}
        collisionPadding={16}
        aria-labelledby={titleId}
        aria-describedby={bodyId}
        className="w-80 max-w-[calc(100vw-2rem)] gap-3 p-4"
        onKeyDown={onKeyDown}
        onOpenAutoFocus={(event) => {
          event.preventDefault();
          nextRef.current?.focus();
        }}
        // The page stays usable while the tour is open; only Escape and the buttons end it.
        onInteractOutside={(event) => {
          event.preventDefault();
        }}
      >
        <div className="flex items-start justify-between gap-2">
          <div aria-live="polite" className="flex flex-col gap-1">
            <p className="text-xs text-muted-foreground">
              {label} · Step {index + 1} of {steps.length}
            </p>
            <h2 id={titleId} className="text-base font-semibold">
              {step.title}
            </h2>
          </div>
          <Button
            variant="ghost"
            size="icon-sm"
            aria-label="End the tour"
            onClick={onClose}
          >
            <XIcon aria-hidden="true" />
          </Button>
        </div>
        <div id={bodyId} className="text-sm text-foreground">
          {step.body}
        </div>
        <div className="flex items-center justify-between gap-2">
          <Button variant="outline" size="sm" disabled={isFirst} onClick={back}>
            Back
          </Button>
          <Button ref={nextRef} size="sm" onClick={next}>
            {isLast ? "Finish" : "Next"}
          </Button>
        </div>
      </PopoverContent>
    </Popover>
  );
}
