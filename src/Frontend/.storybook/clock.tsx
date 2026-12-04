import type { Decorator } from "@storybook/react-vite";
import { FixedNowContext } from "@/shared/hooks/use-minute-clock";

/**
 * For stories whose texts depend on the time ("Due in 45 min", "Overdue by 30 min"): the components' clock
 * (`useMinuteClock`) reads `iso` instead of the time of day, so the fixtures, written relative to the same instant,
 * render the same texts and screenshots every day. The browser's own clock is left alone.
 */
export function withFixedNow(iso: string): Decorator {
  const now = Date.parse(iso);
  return function FixedNowDecorator(Story) {
    return (
      <FixedNowContext value={now}>
        <Story />
      </FixedNowContext>
    );
  };
}
