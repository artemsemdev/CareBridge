import { render, screen, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { HomePage } from "@/app/HomePage";
import { demoPersonas } from "@/shared/auth/demo-personas";
import type { CurrentUser } from "@/shared/auth/types";
import { axe } from "@/test";
import { renderRoute } from "@/test/router";

async function renderHome(user: CurrentUser) {
  const result = renderRoute("/", { user });
  await screen.findByRole(
    "heading",
    { level: 1, name: `Welcome, ${user.name}` },
    { timeout: 5_000 },
  );
  return result;
}

/** The links of Home's "Where to start" section, as name and address. */
function destinations(): [string, string | null][] {
  const section = screen.getByRole("region", { name: "Where to start" });
  return within(section)
    .getAllByRole("link")
    .map((link) => [link.textContent, link.getAttribute("href")]);
}

describe("HomePage", () => {
  it("welcomes Cora and points to her caseload, alerts and tasks", async () => {
    const { container } = await renderHome(demoPersonas.cora);

    expect(destinations()).toEqual([
      ["Open your caseload", "/cases"],
      ["Triage alerts", "/alerts"],
      ["Work the task queue", "/tasks"],
      ["See the dashboard", "/insights"],
      ["Read your notifications", "/inbox"],
    ]);
    expect(screen.queryByText(/walking skeleton/i)).not.toBeInTheDocument();
    expect(await axe(container)).toHaveNoViolations();
  });

  it("points Dr. Lee to the screens a clinician may open", async () => {
    await renderHome(demoPersonas.drLee);

    expect(destinations().map(([name]) => name)).toEqual([
      "Open your caseload",
      "Triage alerts",
      "Work the task queue",
      "See the dashboard",
      "Read your notifications",
    ]);
  });

  it("points Ava to the audit log and her inbox only", async () => {
    await renderHome(demoPersonas.ava);

    expect(destinations()).toEqual([
      ["Check the audit log", "/audit"],
      ["Read your notifications", "/inbox"],
    ]);
  });

  it("tells a signed-out visitor to sign in, with no fake user", async () => {
    const { container } = render(<HomePage user={null} />);

    expect(
      screen.getByRole("heading", { level: 1, name: "CareBridge" }),
    ).toBeInTheDocument();
    expect(
      screen.getByRole("heading", { level: 2, name: "You are not signed in" }),
    ).toBeVisible();
    expect(await axe(container)).toHaveNoViolations();
  });
});
