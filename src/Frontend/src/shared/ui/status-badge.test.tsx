import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { SeverityBadge, StatusBadge } from "@/shared/ui/status-badge";

describe("SeverityBadge", () => {
  it.each([
    ["critical", "Critical", "critical"],
    ["high", "High", "high"],
    ["medium", "Medium", "medium"],
    ["informational", "Informational", "info"],
  ] as const)("shows %s as %j in the %s tone", (severity, label, tone) => {
    render(<SeverityBadge severity={severity} />);

    const badge = screen.getByText(label);
    expect(badge).toHaveAttribute("data-tone", tone);
    // The meaning does not depend on color alone: every tone has a (decorative) icon next to its text.
    expect(badge.querySelector("svg")).toHaveAttribute("aria-hidden", "true");
  });
});

describe("StatusBadge", () => {
  it("renders its content and passes attributes through", () => {
    render(
      <StatusBadge tone="success" title="Synced">
        Up to date
      </StatusBadge>,
    );

    expect(screen.getByText("Up to date")).toHaveAttribute("title", "Synced");
  });
});
