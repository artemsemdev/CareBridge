import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, screen, waitFor, within } from "storybook/test";
import { CaseActionBar } from "@/features/care-management/overview/CaseActionBar";
import { settleAnimations } from "@/features/care-management/testing/animations";
import { buildCaseResponse } from "@/features/care-management/testing/case-fixtures";

const meta = {
  title: "Care Management/Case status actions",
  component: CaseActionBar,
  args: {
    caseItem: buildCaseResponse(),
    onDismissNotice: fn(),
    onTransition: fn(() => Promise.resolve()),
  },
} satisfies Meta<typeof CaseActionBar>;

export default meta;
type Story = StoryObj<typeof meta>;

/** The buttons' text, in order. */
function buttonNames(canvas: HTMLElement) {
  return within(canvas)
    .getAllByRole("button")
    .map((button) => button.textContent);
}

/** An active case: on hold, close or readmitted. Putting it on hold asks for a reason first. */
export const Active: Story = {
  play: async ({ canvas, canvasElement, args, userEvent }) => {
    await expect(buttonNames(canvasElement)).toEqual([
      "Put on hold",
      "Close case",
      "Mark readmitted",
    ]);
    await userEvent.click(canvas.getByRole("button", { name: "Put on hold" }));
    const dialog = await screen.findByRole("dialog", {
      name: "Put case on hold",
    });
    await expect(args.onTransition).not.toHaveBeenCalled();
    await userEvent.type(
      within(dialog).getByLabelText("Reason"),
      "Patient travelling until 10 December.",
    );
    await userEvent.click(
      within(dialog).getByRole("button", { name: "Put on hold" }),
    );
    await expect(args.onTransition).toHaveBeenCalledWith({
      action: "putOnHold",
      reason: "Patient travelling until 10 December.",
    });
    await waitFor(() =>
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument(),
    );
  },
};

/** A case on hold resumes with one click; closing it asks for an outcome. */
export const OnHold: Story = {
  args: {
    caseItem: buildCaseResponse({
      status: "onHold",
      holdReason: "Patient travelling until 10 December.",
    }),
  },
  play: async ({ canvas, canvasElement, args, userEvent }) => {
    await expect(buttonNames(canvasElement)).toEqual([
      "Resume",
      "Close case",
      "Mark readmitted",
    ]);
    await userEvent.click(canvas.getByRole("button", { name: "Resume" }));
    await expect(args.onTransition).toHaveBeenCalledWith({ action: "resume" });

    await userEvent.click(canvas.getByRole("button", { name: "Close case" }));
    const dialog = await screen.findByRole("dialog", { name: "Close case" });
    await expect(dialog).toHaveAccessibleDescription(
      "PT-900001. A closed case cannot be reopened, and its care plan is canceled.",
    );
    await settleAnimations();
  },
};

/** An open case (its plan not active yet) can only be closed. */
export const Open: Story = {
  args: { caseItem: buildCaseResponse({ status: "open" }) },
  play: async ({ canvasElement }) => {
    await expect(buttonNames(canvasElement)).toEqual(["Close case"]);
  },
};

/** A closed case is final: no button, and a note why. */
export const Closed: Story = {
  args: {
    caseItem: buildCaseResponse({
      status: "closed",
      outcome: "goalsMet",
      endedAt: "2026-12-02T16:00:00+00:00",
    }),
  },
  play: async ({ canvas }) => {
    await expect(canvas.queryByRole("button")).not.toBeInTheDocument();
    await expect(
      canvas.getByText("This case is closed, so its status no longer changes."),
    ).toBeVisible();
  },
};

/** While a change is made, its button says so and every button waits. */
export const Running: Story = {
  args: {
    caseItem: buildCaseResponse({
      status: "onHold",
      holdReason: "Patient travelling until 10 December.",
    }),
    running: "resume",
  },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("button", { name: "Resuming…" }),
    ).toBeDisabled();
    await expect(
      canvas.getByRole("button", { name: "Close case" }),
    ).toBeDisabled();
  },
};

/** The case changed since it was read (412): it was reloaded, and the user can retry. */
export const ChangedElsewhere: Story = {
  args: { notice: { kind: "stale" } },
  play: async ({ canvas, args, userEvent }) => {
    const notice = canvas.getByRole("status");
    await expect(notice).toHaveTextContent("The case changed");
    await userEvent.click(
      within(notice).getByRole("button", { name: "Dismiss" }),
    );
    await expect(args.onDismissNotice).toHaveBeenCalledOnce();
  },
};

/** The API refused the change (409): its problem details. */
export const Refused: Story = {
  args: {
    notice: {
      kind: "problem",
      problem: {
        title: "Conflict",
        status: 409,
        detail:
          "Case 019ae0d4-0000-7000-8000-000000000001 is Closed; Close is not allowed in that status.",
        traceId: "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01",
      },
    },
  },
  play: async ({ canvas }) => {
    const alert = canvas.getByRole("alert");
    await expect(alert).toHaveTextContent("Conflict (HTTP 409)");
    await expect(alert).toHaveTextContent("Close is not allowed");
  },
};
