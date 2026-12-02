import { screen } from "@testing-library/react";
import { useState } from "react";
import { describe, expect, it } from "vitest";
import { renderWithProviders } from "@/test";

/** A test-only component: the app has nothing interactive yet. */
function ToggleButton() {
  const [pressed, setPressed] = useState(false);
  return (
    <button
      type="button"
      aria-pressed={pressed}
      onClick={() => {
        setPressed(!pressed);
      }}
    >
      Notifications
    </button>
  );
}

describe("renderWithProviders", () => {
  it("returns a user-event instance that drives the rendered component", async () => {
    const { user } = renderWithProviders(<ToggleButton />);
    const button = screen.getByRole("button", { name: "Notifications" });
    expect(button).toHaveAttribute("aria-pressed", "false");

    await user.click(button);

    expect(button).toHaveAttribute("aria-pressed", "true");
  });

  it("gives every render its own query cache, without retries", () => {
    const first = renderWithProviders(<ToggleButton />).queryClient;
    const second = renderWithProviders(<ToggleButton />).queryClient;

    expect(first).not.toBe(second);
    expect(first.getDefaultOptions().queries?.retry).toBe(false);
  });
});
