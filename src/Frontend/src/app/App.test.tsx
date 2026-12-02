import { screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { App } from "@/app/App";
import { axe, renderWithProviders } from "@/test";

describe("App", () => {
  it("shows the CareBridge heading", () => {
    renderWithProviders(<App />);

    expect(
      screen.getByRole("heading", { level: 1, name: "CareBridge" }),
    ).toBeVisible();
  });

  it("renders its content inside the main landmark", () => {
    renderWithProviders(<App />);

    expect(screen.getByRole("main")).toContainElement(
      screen.getByRole("heading", { level: 1 }),
    );
  });

  it("has no axe violations", async () => {
    const { container } = renderWithProviders(<App />);

    expect(await axe(container)).toHaveNoViolations();
  });
});
