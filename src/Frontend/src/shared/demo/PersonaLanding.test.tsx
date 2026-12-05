import { screen, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { PersonaLanding } from "@/shared/demo/PersonaLanding";
import {
  demoPersonaProfiles,
  profilesFor,
} from "@/shared/demo/persona-profiles";
import { axe, renderWithProviders } from "@/test";

describe("PersonaLanding", () => {
  it("shows one card per persona with its role, what it does and what to try", async () => {
    const { container } = renderWithProviders(
      <main>
        <PersonaLanding personas={demoPersonaProfiles} onSignIn={vi.fn()} />
      </main>,
    );

    const cards = screen.getByRole("list", { name: "Demo personas" });
    expect(
      screen
        .getAllByRole("heading", { level: 2 })
        .map((heading) => heading.textContent),
    ).toEqual(["Cora", "Dr. Lee", "Omar", "Ava"]);
    expect(
      within(cards).getAllByRole("button", { name: /^Sign in as/ }),
    ).toHaveLength(4);
    expect(screen.getByText("Clinician")).toBeVisible();
    expect(screen.getAllByRole("heading", { name: "Try this" })).toHaveLength(
      4,
    );
    expect(
      screen.getByText("Export a case's audit trail as CSV."),
    ).toBeVisible();
    expect(await axe(container)).toHaveNoViolations();
  });

  it("signs the persona in with one click", async () => {
    const onSignIn = vi.fn();
    const { user } = renderWithProviders(
      <PersonaLanding personas={demoPersonaProfiles} onSignIn={onSignIn} />,
    );

    await user.click(screen.getByRole("button", { name: "Sign in as Omar" }));

    expect(onSignIn).toHaveBeenCalledExactlyOnceWith("omar");
  });

  it("shows only the personas offered", () => {
    renderWithProviders(
      <PersonaLanding
        personas={profilesFor(["ava", "cora"])}
        onSignIn={vi.fn()}
      />,
    );

    expect(
      screen
        .getAllByRole("button", { name: /^Sign in as/ })
        .map((button) => button.textContent),
    ).toEqual(["Sign in as Cora", "Sign in as Ava"]);
  });

  it("waits while a persona signs in, and says so", () => {
    renderWithProviders(
      <PersonaLanding
        personas={demoPersonaProfiles}
        onSignIn={vi.fn()}
        pending="dr-lee"
      />,
    );

    expect(screen.getByRole("status")).toHaveTextContent(
      "Signing in as Dr. Lee…",
    );
    const pending = screen.getByRole("button", { name: "Sign in as Dr. Lee" });
    expect(pending).toBeDisabled();
    expect(pending).toHaveAttribute("aria-busy", "true");
    expect(
      screen.getByRole("button", { name: "Sign in as Cora" }),
    ).toBeDisabled();
  });

  it("offers the sign-in form too", async () => {
    const onSignInWithPassword = vi.fn();
    const { user } = renderWithProviders(
      <PersonaLanding
        personas={demoPersonaProfiles}
        onSignIn={vi.fn()}
        onSignInWithPassword={onSignInWithPassword}
      />,
    );

    await user.click(
      screen.getByRole("button", {
        name: "Sign in with a user name and password",
      }),
    );

    expect(onSignInWithPassword).toHaveBeenCalledOnce();
  });
});
