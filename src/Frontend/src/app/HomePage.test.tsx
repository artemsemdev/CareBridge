import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { HomePage } from "@/app/HomePage";
import { demoPersonas } from "@/shared/auth/demo-personas";
import { axe } from "@/test";

describe("HomePage", () => {
  it("welcomes the signed-in user", () => {
    render(<HomePage user={demoPersonas.drLee} />);

    expect(
      screen.getByRole("heading", { level: 1, name: "Welcome, Dr. Lee" }),
    ).toBeVisible();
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
