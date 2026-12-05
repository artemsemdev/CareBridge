import { screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { stubLayoutApis } from "@/shared/testing/browser-apis";
import { ProductTour, tourActiveAttribute } from "@/shared/tour/ProductTour";
import type { TourStep } from "@/shared/tour/ProductTour";
import { axe, renderWithProviders } from "@/test";

const steps: readonly TourStep[] = [
  { id: "welcome", title: "Welcome", body: "A short tour." },
  {
    id: "cases",
    target: "nav-cases",
    side: "right",
    title: "Cases",
    body: "Your caseload.",
  },
  { id: "menu", target: "user-menu", title: "Your menu", body: "Replay it." },
];

function renderTour(onClose = vi.fn(), initialStep?: number) {
  stubLayoutApis();
  const result = renderWithProviders(
    <>
      <button type="button" data-tour="nav-cases">
        Cases
      </button>
      <ProductTour steps={steps} onClose={onClose} initialStep={initialStep} />
    </>,
  );
  return { ...result, onClose };
}

function tourDialog() {
  return screen.getByRole("dialog");
}

describe("ProductTour", () => {
  it("shows the first step, named by its title, with the focus on Next", async () => {
    const { container } = renderTour();

    const dialog = await screen.findByRole("dialog", { name: "Welcome" });
    expect(dialog).toHaveAccessibleDescription("A short tour.");
    expect(dialog).toHaveTextContent("Product tour · Step 1 of 3");
    expect(screen.getByRole("button", { name: "Back" })).toBeDisabled();
    expect(screen.getByRole("button", { name: "Next" })).toHaveFocus();
    expect(await axe(container)).toHaveNoViolations();
    expect(await axe(dialog)).toHaveNoViolations();
  });

  it("goes forward and back with the buttons and outlines the step's element", async () => {
    vi.spyOn(Element.prototype, "getClientRects").mockReturnValue([
      new DOMRect(0, 0, 100, 20),
    ] as unknown as DOMRectList);
    const { user } = renderTour();
    const cases = screen.getByRole("button", { name: "Cases" });

    await user.click(await screen.findByRole("button", { name: "Next" }));

    expect(tourDialog()).toHaveAccessibleName("Cases");
    expect(tourDialog()).toHaveTextContent("Step 2 of 3");
    expect(cases).toHaveAttribute(tourActiveAttribute);

    await user.click(screen.getByRole("button", { name: "Back" }));

    expect(tourDialog()).toHaveAccessibleName("Welcome");
    expect(cases).not.toHaveAttribute(tourActiveAttribute);
    expect(screen.getByRole("button", { name: "Next" })).toHaveFocus();
  });

  it("shows a step whose element is not on screen in the middle", async () => {
    const { user } = renderTour();

    await user.click(await screen.findByRole("button", { name: "Next" }));
    await user.click(screen.getByRole("button", { name: "Next" }));

    expect(tourDialog()).toHaveAccessibleName("Your menu");
    expect(screen.getByRole("button", { name: "Finish" })).toBeVisible();
  });

  it("moves with the arrow keys", async () => {
    const { user } = renderTour();
    await screen.findByRole("dialog", { name: "Welcome" });

    await user.keyboard("{ArrowRight}");
    expect(tourDialog()).toHaveAccessibleName("Cases");

    await user.keyboard("{ArrowRight}");
    expect(tourDialog()).toHaveAccessibleName("Your menu");

    // The last step does not end on an arrow key: only Finish, the close button or Escape do.
    await user.keyboard("{ArrowRight}");
    expect(tourDialog()).toHaveAccessibleName("Your menu");

    await user.keyboard("{ArrowLeft}");
    expect(tourDialog()).toHaveAccessibleName("Cases");
  });

  it("ends with Finish on the last step", async () => {
    const { user, onClose } = renderTour(vi.fn(), 2);

    await user.click(await screen.findByRole("button", { name: "Finish" }));

    expect(onClose).toHaveBeenCalledOnce();
  });

  it("ends with Escape or the close button, not with a click outside", async () => {
    const { user, onClose } = renderTour();
    await screen.findByRole("dialog", { name: "Welcome" });

    await user.click(screen.getByRole("button", { name: "Cases" }));
    expect(onClose).not.toHaveBeenCalled();

    await user.click(screen.getByRole("button", { name: "Next" }));
    await user.keyboard("{Escape}");
    expect(onClose).toHaveBeenCalledOnce();

    await user.click(screen.getByRole("button", { name: "End the tour" }));
    expect(onClose).toHaveBeenCalledTimes(2);
  });

  it("starts at the given step, kept within the steps", async () => {
    renderTour(vi.fn(), 9);

    expect(
      await screen.findByRole("dialog", { name: "Your menu" }),
    ).toHaveTextContent("Step 3 of 3");
  });
});
