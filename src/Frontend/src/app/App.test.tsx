import { screen } from "@testing-library/react";
import { beforeEach, describe, expect, it } from "vitest";
import { App } from "@/app/App";
import { stubLayoutApis, stubMatchMedia } from "@/shared/testing/browser-apis";
import { axe, renderWithProviders } from "@/test";

beforeEach(() => {
  stubMatchMedia();
  stubLayoutApis();
});

describe("App", () => {
  it("renders the home page inside the shell's main landmark", () => {
    renderWithProviders(<App />);

    // Tests run as a development build, so the shell shows the development fixture user (src/app/dev-user.ts).
    const heading = screen.getByRole("heading", {
      level: 1,
      name: "Welcome, Cora",
    });
    expect(screen.getByRole("main")).toContainElement(heading);
    expect(screen.getByRole("navigation", { name: "Main" })).toBeVisible();
  });

  it("has no axe violations", async () => {
    const { container } = renderWithProviders(<App />);

    expect(await axe(container)).toHaveNoViolations();
  });
});
