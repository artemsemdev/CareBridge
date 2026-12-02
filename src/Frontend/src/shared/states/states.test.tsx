import { render, screen, within } from "@testing-library/react";
import { userEvent } from "@testing-library/user-event";
import { InboxIcon } from "lucide-react";
import { useState } from "react";
import { describe, expect, it, vi } from "vitest";
import { ApiError } from "@/shared/api";
import { EmptyState } from "@/shared/states/EmptyState";
import { ErrorBoundary } from "@/shared/states/ErrorBoundary";
import { LoadingSkeleton } from "@/shared/states/LoadingSkeleton";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import { Button } from "@/shared/ui/button";
import { axe } from "@/test";

describe("ProblemDetailsAlert", () => {
  const problem = {
    title: "The task could not be saved",
    status: 400,
    detail: "Some values are not valid.",
    traceId: "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01",
    errors: { dueDate: ["The due date must be in the future."] },
  };

  it("shows the title, status, detail, validation errors and trace ID", () => {
    render(
      <ProblemDetailsAlert
        problem={problem}
        action={<Button>Try again</Button>}
      />,
    );
    const alert = screen.getByRole("alert");

    expect(alert).toHaveTextContent("The task could not be saved (HTTP 400)");
    expect(alert).toHaveTextContent("Some values are not valid.");
    expect(
      within(alert).getByRole("list", { name: "Validation errors" }),
    ).toHaveTextContent("dueDate: The due date must be in the future.");
    expect(alert).toHaveTextContent(`Reference: ${problem.traceId}`);
    expect(
      within(alert).getByRole("button", { name: "Try again" }),
    ).toBeVisible();
  });

  it("falls back to a generic title", () => {
    render(<ProblemDetailsAlert problem={{}} />);

    expect(screen.getByRole("alert")).toHaveTextContent(
      /^Something went wrong$/,
    );
  });

  it("has no axe violations", async () => {
    const { container } = render(<ProblemDetailsAlert problem={problem} />);

    expect(await axe(container)).toHaveNoViolations();
  });
});

describe("ErrorBoundary", () => {
  function Page({ fail }: { fail: boolean }) {
    if (fail) {
      throw new ApiError({
        status: 404,
        title: "Case not found",
        traceId: "trace-1",
      });
    }
    return <p>Case 42</p>;
  }

  function Harness() {
    const [fail, setFail] = useState(true);
    return (
      <>
        <button
          type="button"
          onClick={() => {
            setFail(false);
          }}
        >
          Fix the backend
        </button>
        <ErrorBoundary>
          <Page fail={fail} />
        </ErrorBoundary>
      </>
    );
  }

  it("shows a render error as problem details and renders again on retry", async () => {
    // React reports the caught error on the console; the test expects it.
    vi.spyOn(console, "error").mockImplementation(() => undefined);
    const user = userEvent.setup();
    render(<Harness />);

    expect(screen.getByRole("alert")).toHaveTextContent(
      "Case not found (HTTP 404)",
    );
    expect(screen.getByRole("alert")).toHaveTextContent("Reference: trace-1");

    await user.click(screen.getByRole("button", { name: "Fix the backend" }));
    await user.click(screen.getByRole("button", { name: "Try again" }));

    expect(screen.getByText("Case 42")).toBeVisible();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("clears the error when a reset key changes", () => {
    vi.spyOn(console, "error").mockImplementation(() => undefined);
    const { rerender } = render(
      <ErrorBoundary resetKeys={["/cases/42"]}>
        <Page fail />
      </ErrorBoundary>,
    );
    expect(screen.getByRole("alert")).toBeInTheDocument();

    rerender(
      <ErrorBoundary resetKeys={["/cases"]}>
        <Page fail={false} />
      </ErrorBoundary>,
    );

    expect(screen.getByText("Case 42")).toBeVisible();
  });
});

describe("EmptyState", () => {
  it("shows the title at the chosen heading level, the description and the action", () => {
    render(
      <EmptyState
        icon={InboxIcon}
        title="No notifications"
        description="You're all caught up."
        action={<Button>Open settings</Button>}
        headingLevel={3}
      />,
    );

    expect(
      screen.getByRole("heading", { level: 3, name: "No notifications" }),
    ).toBeVisible();
    expect(screen.getByText("You're all caught up.")).toBeVisible();
    expect(screen.getByRole("button", { name: "Open settings" })).toBeVisible();
  });

  it("defaults to a level 2 heading", async () => {
    const { container } = render(<EmptyState title="No cases yet" />);

    expect(
      screen.getByRole("heading", { level: 2, name: "No cases yet" }),
    ).toBeVisible();
    expect(await axe(container)).toHaveNoViolations();
  });
});

describe("LoadingSkeleton", () => {
  it.each(["list", "table", "cards"] as const)(
    "announces the %s placeholder once, by its label",
    async (variant) => {
      const { container } = render(
        <LoadingSkeleton variant={variant} rows={2} label="Loading cases…" />,
      );

      expect(screen.getByRole("status")).toHaveTextContent(/^Loading cases…$/);
      expect(await axe(container)).toHaveNoViolations();
    },
  );
});
