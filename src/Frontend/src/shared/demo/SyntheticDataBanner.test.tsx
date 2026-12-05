import { screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { formatResetTime } from "@/shared/demo/format";
import { SyntheticDataBanner } from "@/shared/demo/SyntheticDataBanner";
import { axe, renderWithProviders } from "@/test";

describe("SyntheticDataBanner", () => {
  it("says the data is synthetic and not a medical device, with the last reset in UTC", async () => {
    const { container } = renderWithProviders(
      <SyntheticDataBanner lastResetAt="2026-12-05T06:00:00Z" />,
    );

    const banner = screen.getByRole("region", {
      name: "Synthetic data notice",
    });
    expect(banner).toHaveTextContent("Synthetic data — not a medical device");
    expect(banner).toHaveTextContent(
      "Demo data last reset 5 Dec 2026, 06:00 UTC",
    );
    expect(banner.querySelector("time")).toHaveAttribute(
      "datetime",
      "2026-12-05T06:00:00Z",
    );
    expect(await axe(container)).toHaveNoViolations();
  });

  it.each([
    ["no status", undefined],
    ["no reset yet", null],
    ["an unreadable time", "soon"],
  ])("shows the notice without a reset time for %s", (_case, lastResetAt) => {
    renderWithProviders(<SyntheticDataBanner lastResetAt={lastResetAt} />);

    const banner = screen.getByRole("region", {
      name: "Synthetic data notice",
    });
    expect(banner).toHaveTextContent("Synthetic data — not a medical device");
    expect(banner).not.toHaveTextContent("last reset");
  });
});

describe("formatResetTime", () => {
  it("writes the time in UTC, whatever the browser's zone", () => {
    expect(formatResetTime("2026-12-05T23:30:00-02:00")).toBe(
      "6 Dec 2026, 01:30 UTC",
    );
  });
});
