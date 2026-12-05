import * as React from "react";
import { cn } from "cn";

// CareBridge: the focus ring is the opaque --ring, or --destructive on an invalid field (shadcn/ui: at 50 % and
// 20 %, which a focused invalid field barely showed), and meets the 3:1 of WCAG 1.4.11
// against the background (docs/accessibility.md). A date or time input shows it on :focus too: its calendar button is a
// tab stop of its own, on which Chrome does not match :focus-visible, so it had no visible focus (WCAG 2.4.7).
function Input({ className, type, ...props }: React.ComponentProps<"input">) {
  return (
    <input
      type={type}
      data-slot="input"
      className={cn(
        "h-8 w-full min-w-0 rounded-lg border border-input bg-transparent px-2.5 py-1 text-base transition-colors outline-none file:inline-flex file:h-6 file:border-0 file:bg-transparent file:text-sm file:font-medium file:text-foreground placeholder:text-muted-foreground focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring disabled:pointer-events-none disabled:cursor-not-allowed disabled:bg-input/50 disabled:opacity-50 aria-invalid:border-destructive aria-invalid:ring-3 aria-invalid:ring-destructive/20 aria-invalid:focus-visible:ring-destructive md:text-sm dark:bg-input/30 dark:disabled:bg-input/80 dark:aria-invalid:border-destructive/50 dark:aria-invalid:ring-destructive/40 dark:aria-invalid:focus-visible:ring-destructive [&:is([type=date],[type=time],[type=datetime-local]):focus]:border-ring [&:is([type=date],[type=time],[type=datetime-local]):focus]:ring-3 [&:is([type=date],[type=time],[type=datetime-local]):focus]:ring-ring",
        className,
      )}
      {...props}
    />
  );
}

export { Input };
