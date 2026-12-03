import { screen, waitFor, within } from "@testing-library/react";
import { http } from "msw";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { carePlanQueryOptions } from "@/features/care-management/api/care-plan";
import {
  buildCarePlan,
  buildCaseResponse,
  buildMilestone,
  carePlanSummaryOf,
  caseId,
  fixtureToday,
  mixedCarePlan,
} from "@/features/care-management/testing/case-fixtures";
import { CarePlanApiFake } from "@/features/care-management/testing/handlers";
import { problemResponse } from "@/shared/api/testing/bff";
import { demoPersonas } from "@/shared/auth/demo-personas";
import type { CurrentUser } from "@/shared/auth/types";
import { axe, server } from "@/test";
import { renderRoute } from "@/test/router";

// The Care plan tab of a case (/cases/$caseId?tab=care-plan, #67) against a stateful fake of the Care Management API
// (testing/handlers.ts): the milestones and their states, complete and skip with If-Match, the cache after a change,
// the 412 and 409 answers, and who sees the actions.

const followUpCall = "Follow-up phone call within 48 hours of discharge";

/** Serves `plan` for case 1 through the fake and counts the requests for the case and for the plan. */
function serve(plan = buildCarePlan()) {
  const fake = new CarePlanApiFake(
    buildCaseResponse({ carePlan: carePlanSummaryOf(plan) }),
    plan,
  );
  const reads = { case: 0, plan: 0 };
  const countReads = ({ request }: { request: Request }) => {
    const { pathname } = new URL(request.url);
    if (request.method !== "GET") {
      return;
    }
    if (pathname.endsWith("/care-plan")) {
      reads.plan += 1;
    } else if (pathname.endsWith(caseId(1))) {
      reads.case += 1;
    }
  };
  server.events.on("request:start", countReads);
  stopCounting.push(() => {
    server.events.removeListener("request:start", countReads);
  });
  server.use(...fake.handlers());
  return { fake, reads };
}

const stopCounting: (() => void)[] = [];

async function renderCarePlan(user: CurrentUser = demoPersonas.cora) {
  const result = renderRoute(`/cases/${caseId(1)}?tab=care-plan`, { user });
  // The first render of a file loads the route's code, which takes longer with coverage on.
  await screen.findByRole(
    "list",
    { name: "Milestones by due date" },
    { timeout: 5_000 },
  );
  return result;
}

/** The milestone item with this title. */
function milestone(title: string) {
  const item = screen
    .getAllByRole("listitem")
    .find((candidate) =>
      within(candidate).queryByRole("heading", { level: 3, name: title }),
    );
  if (item === undefined) {
    throw new Error(`No milestone "${title}".`);
  }
  return item;
}

function progressText() {
  return screen
    .getByRole("progressbar", { name: "Care plan progress" })
    .getAttribute("aria-valuetext");
}

describe("CarePlanTab", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(`${fixtureToday}T10:00:00Z`));
  });

  afterEach(() => {
    vi.useRealTimers();
    stopCounting.splice(0).forEach((stop) => {
      stop();
    });
  });

  it("lists the milestones by due date, each with its state", async () => {
    serve(mixedCarePlan);
    const { container } = await renderCarePlan();

    const items = within(
      screen.getByRole("list", { name: "Milestones by due date" }),
    ).getAllByRole("listitem");
    expect(
      items.map((item) => within(item).getByRole("heading").textContent),
    ).toEqual([
      followUpCall,
      "Medication reconciliation",
      "Heart-failure education session",
      "Cardiology or primary care follow-up appointment",
      "Daily weight log reviewed",
      "Thirty-day care review",
    ]);
    expect(
      items.map(
        (item) =>
          within(item).getByText(
            /^(Completed|Missed|Skipped|Overdue|Due|Upcoming)$/,
          ).textContent,
      ),
    ).toEqual(["Completed", "Missed", "Skipped", "Overdue", "Due", "Upcoming"]);
    expect(milestone(followUpCall)).toHaveTextContent(
      "Completed on 26 Nov 2026 by a coordinator.",
    );
    expect(milestone("Heart-failure education session")).toHaveTextContent(
      "Skipped on 29 Nov 2026: Attended the education class before discharge.",
    );
    expect(milestone("Medication reconciliation")).toHaveTextContent(
      "Missed on 1 Dec 2026",
    );
    expect(progressText()).toBe("3 of 6 milestones resolved");

    // Only the open milestones (overdue, due, upcoming) can be completed or skipped.
    expect(screen.getAllByRole("button", { name: /^Complete / })).toHaveLength(
      3,
    );
    expect(
      within(milestone(followUpCall)).queryByRole("button"),
    ).not.toBeInTheDocument();
    expect(await axe(container)).toHaveNoViolations();
  });

  it("completes a milestone over the plan's ETag and shows the result at once", async () => {
    const { fake, reads } = serve();
    const { queryClient, user } = await renderCarePlan();

    await user.click(
      screen.getByRole("button", { name: `Complete ${followUpCall}` }),
    );

    expect(
      await within(milestone(followUpCall)).findByText("Completed"),
    ).toBeVisible();
    expect(fake.calls).toEqual([
      {
        action: "complete",
        milestoneId: buildMilestone(1).id,
        ifMatch: '"1"',
        body: undefined,
      },
    ]);
    expect(progressText()).toBe("1 of 3 milestones resolved");
    expect(await screen.findByText(`Completed: ${followUpCall}`)).toBeVisible();
    // The answer replaced the cached plan and its ETag; the plan was not fetched again.
    expect(
      queryClient.getQueryData(carePlanQueryOptions(caseId(1)).queryKey)?.etag,
    ).toBe('"2"');
    expect(reads.plan).toBe(1);
    // The case was invalidated and refetched, so the Overview agrees.
    await waitFor(() => {
      expect(reads.case).toBe(2);
    });
    await user.click(screen.getByRole("tab", { name: "Overview" }));
    expect(
      screen.getByRole("progressbar", { name: "Care plan progress" }),
    ).toHaveAttribute("aria-valuetext", "1 of 3 milestones resolved");
  });

  it("asks for a reason before skipping a milestone", async () => {
    const { fake } = serve();
    const { user } = await renderCarePlan();

    await user.click(
      screen.getByRole("button", { name: `Skip ${followUpCall}` }),
    );
    const dialog = await screen.findByRole("dialog", {
      name: "Skip milestone",
    });
    expect(dialog).toHaveAccessibleDescription(followUpCall);
    const reason = within(dialog).getByLabelText("Reason");
    expect(reason).toHaveFocus();

    await user.type(reason, "   ");
    await user.click(
      within(dialog).getByRole("button", { name: "Skip milestone" }),
    );

    expect(reason).toHaveAccessibleDescription(
      /^Enter why this milestone does not apply to the patient\./,
    );
    expect(reason).toHaveAttribute("aria-invalid", "true");
    expect(reason).toHaveFocus();
    expect(fake.calls).toEqual([]);

    await user.type(reason, "Called by the cardiology team instead.");
    await user.click(
      within(dialog).getByRole("button", { name: "Skip milestone" }),
    );

    await waitFor(() => {
      expect(dialog).not.toBeInTheDocument();
    });
    expect(fake.calls).toEqual([
      {
        action: "skip",
        milestoneId: buildMilestone(1).id,
        ifMatch: '"1"',
        body: { reason: "Called by the cardiology team instead." },
      },
    ]);
    expect(milestone(followUpCall)).toHaveTextContent(
      "Skipped on 3 Dec 2026: Called by the cardiology team instead.",
    );
  });

  it("closes the skip dialog without skipping on Cancel", async () => {
    const { fake } = serve();
    const { user } = await renderCarePlan();

    await user.click(
      screen.getByRole("button", { name: `Skip ${followUpCall}` }),
    );
    const dialog = await screen.findByRole("dialog", {
      name: "Skip milestone",
    });
    await user.click(within(dialog).getByRole("button", { name: "Cancel" }));

    await waitFor(() => {
      expect(dialog).not.toBeInTheDocument();
    });
    expect(fake.calls).toEqual([]);
  });

  it("reloads a plan that changed elsewhere (412) and lets the user retry", async () => {
    const { fake, reads } = serve();
    const { user } = await renderCarePlan();
    fake.changeElsewhere();

    await user.click(
      screen.getByRole("button", { name: `Complete ${followUpCall}` }),
    );

    const title = await screen.findByText("The care plan changed");
    // A status, not an alert: the plan is still there to retry on.
    expect(title.closest("[role=status]")).toHaveTextContent(
      /so your change was not made/,
    );
    await waitFor(() => {
      expect(reads.plan).toBe(2);
    });
    expect(within(milestone(followUpCall)).getByText("Upcoming")).toBeVisible();

    await user.click(
      screen.getByRole("button", { name: `Complete ${followUpCall}` }),
    );

    expect(
      await within(milestone(followUpCall)).findByText("Completed"),
    ).toBeVisible();
    expect(fake.calls.map((call) => call.ifMatch)).toEqual(['"1"', '"2"']);
    expect(screen.queryByText("The care plan changed")).not.toBeInTheDocument();
  });

  it("shows the problem details of a refused change (409)", async () => {
    const { fake } = serve();
    fake.respond = () =>
      problemResponse(409, {
        title: "Conflict",
        detail:
          "Milestone follow-up-call-48h is missed and cannot be completed.",
      });
    const { user } = await renderCarePlan();

    await user.click(
      screen.getByRole("button", { name: `Complete ${followUpCall}` }),
    );

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent("Conflict (HTTP 409)");
    expect(alert).toHaveTextContent(
      "Milestone follow-up-call-48h is missed and cannot be completed.",
    );

    await user.click(within(alert).getByRole("button", { name: "Dismiss" }));

    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it.each([
    ["a clinician", demoPersonas.drLee, true],
    ["an operations manager", demoPersonas.omar, false],
  ])(
    "shows the actions to %s only with careplans.write",
    async (_, user, canChange) => {
      serve();
      await renderCarePlan(user);

      expect(
        screen.queryAllByRole("button", { name: /^(Complete|Skip) / }),
      ).toHaveLength(canChange ? 6 : 0);
      expect(
        screen.queryByText(
          "Your role can read this plan but not change it.",
        ) !== null,
      ).toBe(!canChange);
    },
  );

  it("offers no actions on a plan that is no longer active", async () => {
    serve(
      buildCarePlan({
        status: "canceled",
        cancellationReason: "The patient was readmitted.",
      }),
    );
    await renderCarePlan();

    expect(
      screen.getByText(
        "The plan was canceled, so its milestones no longer change. Reason: The patient was readmitted.",
      ),
    ).toBeVisible();
    expect(
      screen.queryAllByRole("button", { name: /^Complete / }),
    ).toHaveLength(0);
  });

  it("shows the problem details of a plan that failed to load, with a retry", async () => {
    let fail = true;
    server.use(
      http.get("/api/care-management/v1/cases/:id/care-plan", () =>
        fail ? problemResponse(503) : undefined,
      ),
    );
    const { user } = renderRoute(`/cases/${caseId(1)}?tab=care-plan`, {
      user: demoPersonas.cora,
    });

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent("Something went wrong (HTTP 503)");
    fail = false;
    await user.click(within(alert).getByRole("button", { name: "Try again" }));

    expect(
      await screen.findByRole("list", { name: "Milestones by due date" }),
    ).toBeVisible();
  });
});
