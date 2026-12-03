import { render, screen, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { App } from "@/app/App";
import { demoPersonas } from "@/shared/auth/demo-personas";
import { sessionHandler } from "@/shared/auth/testing/bff-session";
import { stubLayoutApis, stubMatchMedia } from "@/shared/testing/browser-apis";
import { axe, server } from "@/test";

// The app as main.tsx mounts it: on the browser's history (jsdom's location), with the session from /bff/user.

beforeEach(() => {
  stubMatchMedia();
  stubLayoutApis();
});

afterEach(() => {
  window.history.replaceState(null, "", "/");
});

describe("App", () => {
  it("shows an anonymous visitor the signed-out home page, with a sign-in", async () => {
    const { container } = render(<App />);

    expect(
      await screen.findByRole("heading", { name: "You are not signed in" }),
    ).toBeVisible();
    expect(screen.getByRole("button", { name: "Sign in" })).toBeVisible();
    expect(await axe(container)).toHaveNoViolations();
  });

  it("renders the signed-in user's home page inside the shell's main landmark", async () => {
    server.use(sessionHandler(demoPersonas.cora));
    const { container } = render(<App />);

    const heading = await screen.findByRole("heading", {
      level: 1,
      name: "Welcome, Cora",
    });
    expect(screen.getByRole("main")).toContainElement(heading);
    expect(screen.getByRole("navigation", { name: "Main" })).toBeVisible();
    expect(await axe(container)).toHaveNoViolations();
  });

  it("restores a deep link with filters on a reload: the address is the state", async () => {
    // A reload of /cases?status=onHold&patientRef=PT-9000: the BFF serves index.html for the path, and the app starts
    // there.
    window.history.replaceState(
      null,
      "",
      "/cases?status=onHold&patientRef=PT-9000",
    );
    server.use(sessionHandler(demoPersonas.drLee));
    render(<App />);

    expect(
      await screen.findByRole("heading", { level: 1, name: "Cases" }),
    ).toBeVisible();
    const filters = screen.getByRole("group", { name: "Filter by status" });
    expect(
      within(filters).getByRole("button", { name: "On hold" }),
    ).toHaveAttribute("aria-pressed", "true");
    expect(screen.getByLabelText("Patient reference")).toHaveValue("PT-9000");
    expect(window.location.pathname + window.location.search).toBe(
      "/cases?status=onHold&patientRef=PT-9000",
    );
  });
});
