import { screen, waitFor, within } from "@testing-library/react";
import type { UserEvent } from "@testing-library/user-event";
import { http } from "msw";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CaseAction } from "@/features/care-management/api/case-transitions";
import {
  caseKeys,
  caseQueryOptions,
} from "@/features/care-management/api/cases";
import {
  buildCarePlan,
  buildCaseResponse,
  carePlanSummaryOf,
  caseId,
  fixtureToday,
} from "@/features/care-management/testing/case-fixtures";
import { CarePlanApiFake } from "@/features/care-management/testing/handlers";
import type {
  CarePlanStatus,
  CaseResponse,
  CaseStatus,
} from "@/shared/api/generated/care-management";
import { problemResponse } from "@/shared/api/testing/bff";
import { demoPersonas } from "@/shared/auth/demo-personas";
import type { CurrentUser } from "@/shared/auth/types";
import { axe, server } from "@/test";
import { renderRoute } from "@/test/router";

// The status changes on a case's Overview (/cases/$caseId, #210) against a stateful fake of the Care Management API
// (testing/handlers.ts): which changes each status and role gets, each change from each status it is allowed in, the
// reason, outcome and confirmation dialogs, If-Match, the cache after a change (the case, the care plan, the lists),
// and the 412 and 409 answers.

const holdReason = "Patient travelling until 10 December.";

/** A case of `status` with the facts that go with it, and the plan status that goes with that. */
const statusFixtures: Record<
  CaseStatus,
  { caseItem: Partial<CaseResponse>; plan: CarePlanStatus }
> = {
  open: { caseItem: { status: "open" }, plan: "draft" },
  active: { caseItem: { status: "active" }, plan: "active" },
  onHold: { caseItem: { status: "onHold", holdReason }, plan: "active" },
  closed: {
    caseItem: {
      status: "closed",
      outcome: "goalsMet",
      endedAt: "2026-12-02T16:00:00+00:00",
    },
    plan: "canceled",
  },
  readmitted: {
    caseItem: { status: "readmitted", endedAt: "2026-12-02T16:00:00+00:00" },
    plan: "canceled",
  },
};

/** The buttons each status offers, in order. */
const buttonsByStatus: Record<CaseStatus, string[]> = {
  open: ["Close case"],
  active: ["Put on hold", "Close case", "Mark readmitted"],
  onHold: ["Resume", "Close case", "Mark readmitted"],
  closed: [],
  readmitted: [],
};

const stopCounting: (() => void)[] = [];

/** Serves case 1 in `status` through the fake and counts the requests for the case and for its plan. */
function serve(status: CaseStatus = "active") {
  const fixture = statusFixtures[status];
  const plan = buildCarePlan({ status: fixture.plan });
  const fake = new CarePlanApiFake(
    buildCaseResponse({
      carePlan: carePlanSummaryOf(plan),
      ...fixture.caseItem,
    }),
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

async function renderOverview(user: CurrentUser = demoPersonas.cora) {
  const result = renderRoute(`/cases/${caseId(1)}`, { user });
  // The first render of a file loads the route's code, which takes longer with coverage on.
  await screen.findByRole(
    "heading",
    { level: 1, name: "PT-900001" },
    { timeout: 5_000 },
  );
  return result;
}

function actionsRegion() {
  return screen.getByRole("region", { name: "Case status actions" });
}

function actionButtons() {
  return within(actionsRegion())
    .queryAllByRole("button")
    .map((button) => button.textContent);
}

function caseHeader() {
  const header = screen
    .getByRole("heading", { level: 1, name: "PT-900001" })
    .closest("header");
  if (header === null) {
    throw new Error("The case has no header.");
  }
  return header;
}

function actionButton(name: string) {
  return within(actionsRegion()).getByRole("button", { name });
}

/** The success toast shows. Sonner keeps its toasts across the tests of a file, so an earlier one may show it too. */
async function expectToast(message: string) {
  const [toast] = await screen.findAllByText(message);
  expect(toast).toBeVisible();
}

/** Makes a change through the page as a coordinator would: the button, then its dialog, filled in and confirmed. */
async function perform(user: UserEvent, action: CaseAction) {
  switch (action) {
    case "resume": {
      await user.click(actionButton("Resume"));
      return;
    }
    case "putOnHold": {
      await user.click(actionButton("Put on hold"));
      const dialog = await screen.findByRole("dialog", {
        name: "Put case on hold",
      });
      await user.type(within(dialog).getByLabelText("Reason"), holdReason);
      await user.click(
        within(dialog).getByRole("button", { name: "Put on hold" }),
      );
      return;
    }
    case "close": {
      await user.click(actionButton("Close case"));
      const dialog = await screen.findByRole("dialog", { name: "Close case" });
      await user.selectOptions(
        within(dialog).getByLabelText("Outcome"),
        "Goals met",
      );
      await user.click(
        within(dialog).getByRole("button", { name: "Close case" }),
      );
      return;
    }
    case "markReadmitted": {
      await user.click(actionButton("Mark readmitted"));
      const dialog = await screen.findByRole("dialog", {
        name: "Mark patient readmitted",
      });
      await user.click(
        within(dialog).getByRole("button", { name: "Mark readmitted" }),
      );
      return;
    }
  }
}

describe("the case status actions", () => {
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

  it.each<CaseStatus>(["open", "active", "onHold"])(
    "offer a coordinator only the changes allowed from %s",
    async (status) => {
      serve(status);
      const { container } = await renderOverview();

      expect(actionButtons()).toEqual(buttonsByStatus[status]);
      expect(await axe(container)).toHaveNoViolations();
    },
  );

  it.each<[CaseStatus, string]>([
    ["closed", "This case is closed, so its status no longer changes."],
    ["readmitted", "This case is readmitted, so its status no longer changes."],
  ])("offer no change on a %s case, and say why", async (status, note) => {
    serve(status);
    await renderOverview();

    expect(actionButtons()).toEqual([]);
    expect(within(actionsRegion()).getByText(note)).toBeVisible();
  });

  it.each([
    ["a clinician", demoPersonas.drLee],
    ["an operations manager", demoPersonas.omar],
  ])("are hidden from %s, without cases.write", async (_, user) => {
    serve("active");
    await renderOverview(user);

    expect(
      screen.getByRole("region", { name: "Key dates" }),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole("region", { name: "Case status actions" }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: /^(Put on hold|Close case)$/ }),
    ).not.toBeInTheDocument();
  });

  it.each<[CaseStatus, CaseAction, CaseStatus, string]>([
    ["open", "close", "closed", "Closed"],
    ["active", "putOnHold", "onHold", "On hold"],
    ["active", "close", "closed", "Closed"],
    ["active", "markReadmitted", "readmitted", "Readmitted"],
    ["onHold", "resume", "active", "Active"],
    ["onHold", "close", "closed", "Closed"],
    ["onHold", "markReadmitted", "readmitted", "Readmitted"],
  ])(
    "from %s, %s makes the case %s at once, over its ETag",
    async (from, action, to, label) => {
      const { fake, reads } = serve(from);
      const { user, queryClient } = await renderOverview();

      await perform(user, action);

      expect(await within(caseHeader()).findByText(label)).toBeVisible();
      expect(fake.transitionCalls).toHaveLength(1);
      expect(fake.transitionCalls[0]?.ifMatch).toBe('"case-1"');
      expect(fake.transitionCalls[0]?.body.action).toBe(action);
      // The answer replaced the cached case and its ETag; the case was not fetched again.
      expect(
        queryClient.getQueryData(caseQueryOptions(caseId(1)).queryKey)?.etag,
      ).toBe('"case-2"');
      expect(reads.case).toBe(1);
      // The buttons follow the new status.
      expect(actionButtons()).toEqual(buttonsByStatus[to]);
    },
  );

  it("asks for a reason before putting a case on hold", async () => {
    const { fake } = serve("active");
    const { user } = await renderOverview();

    await user.click(actionButton("Put on hold"));
    const dialog = await screen.findByRole("dialog", {
      name: "Put case on hold",
    });
    expect(dialog).toHaveAccessibleDescription("PT-900001");
    const reason = within(dialog).getByLabelText("Reason");
    expect(reason).toHaveFocus();
    expect(await axe(dialog)).toHaveNoViolations();

    await user.type(reason, "   ");
    await user.click(
      within(dialog).getByRole("button", { name: "Put on hold" }),
    );

    expect(reason).toHaveAccessibleDescription(
      /^Enter why follow-up pauses for this patient\./,
    );
    expect(reason).toHaveAttribute("aria-invalid", "true");
    expect(reason).toHaveFocus();
    expect(fake.transitionCalls).toEqual([]);

    await user.type(reason, ` ${holdReason} `);
    await user.click(
      within(dialog).getByRole("button", { name: "Put on hold" }),
    );

    await waitFor(() => {
      expect(dialog).not.toBeInTheDocument();
    });
    expect(fake.transitionCalls).toEqual([
      {
        ifMatch: '"case-1"',
        body: { action: "putOnHold", reason: holdReason },
      },
    ]);
    expect(screen.getByRole("region", { name: "Key dates" })).toHaveTextContent(
      `Hold reason${holdReason}`,
    );
    await expectToast("Case put on hold");
  });

  it("closes the hold dialog without a change on Cancel", async () => {
    const { fake } = serve("active");
    const { user } = await renderOverview();

    await user.click(actionButton("Put on hold"));
    const dialog = await screen.findByRole("dialog", {
      name: "Put case on hold",
    });
    await user.click(within(dialog).getByRole("button", { name: "Cancel" }));

    await waitFor(() => {
      expect(dialog).not.toBeInTheDocument();
    });
    expect(fake.transitionCalls).toEqual([]);
    expect(within(caseHeader()).getByText("Active")).toBeVisible();
  });

  it("asks for an outcome before closing, and shows the plan canceled after", async () => {
    const { fake, reads } = serve("active");
    const { user, queryClient } = await renderOverview();
    // The plan and a list are cached already: both must be read again after the close.
    await user.click(screen.getByRole("tab", { name: "Care plan" }));
    await screen.findByRole("list", { name: "Milestones by due date" });
    await user.click(screen.getByRole("tab", { name: "Overview" }));
    queryClient.setQueryData(caseKeys.list({}), { pages: [], pageParams: [] });

    await user.click(actionButton("Close case"));
    const dialog = await screen.findByRole("dialog", { name: "Close case" });
    expect(dialog).toHaveAccessibleDescription(
      "PT-900001. A closed case cannot be reopened, and its care plan is canceled.",
    );
    const outcome = within(dialog).getByLabelText("Outcome");
    expect(
      within(outcome)
        .getAllByRole("option")
        .map((option) => option.textContent),
    ).toEqual([
      "Choose an outcome",
      "Goals met",
      "Patient declined",
      "Care transferred",
      "Lost to follow-up",
      "Administrative closure",
    ]);
    expect(await axe(dialog)).toHaveNoViolations();

    await user.click(
      within(dialog).getByRole("button", { name: "Close case" }),
    );

    expect(outcome).toHaveAccessibleDescription("Choose how the case ended.");
    expect(outcome).toHaveAttribute("aria-invalid", "true");
    expect(outcome).toHaveFocus();
    expect(fake.transitionCalls).toEqual([]);

    await user.selectOptions(outcome, "Lost to follow-up");
    await user.click(
      within(dialog).getByRole("button", { name: "Close case" }),
    );

    await waitFor(() => {
      expect(dialog).not.toBeInTheDocument();
    });
    expect(fake.transitionCalls).toEqual([
      {
        ifMatch: '"case-1"',
        body: { action: "close", outcome: "lostToFollowUp" },
      },
    ]);
    expect(within(caseHeader()).getByText("Closed")).toBeVisible();
    expect(screen.getByRole("region", { name: "Key dates" })).toHaveTextContent(
      "OutcomeLost to follow-up",
    );
    expect(
      screen.getByRole("region", { name: "Care plan progress" }),
    ).toHaveTextContent("Canceled plan");
    expect(queryClient.getQueryState(caseKeys.list({}))?.isInvalidated).toBe(
      true,
    );
    await expectToast("Case closed");

    await user.click(screen.getByRole("tab", { name: "Care plan" }));

    expect(
      await screen.findByText(
        "The plan was canceled, so its milestones no longer change. Reason: The case was closed.",
      ),
    ).toBeVisible();
    expect(reads.plan).toBe(2);
    expect(
      screen.queryAllByRole("button", { name: /^Complete / }),
    ).toHaveLength(0);
  });

  it("confirms a readmission before recording it", async () => {
    const { fake } = serve("onHold");
    const { user } = await renderOverview();

    await user.click(actionButton("Mark readmitted"));
    let dialog = await screen.findByRole("dialog", {
      name: "Mark patient readmitted",
    });
    expect(dialog).toHaveAccessibleDescription(
      "PT-900001 was admitted to hospital again. This ends the case for good and cancels its care plan.",
    );
    expect(await axe(dialog)).toHaveNoViolations();
    await user.click(within(dialog).getByRole("button", { name: "Cancel" }));
    await waitFor(() => {
      expect(dialog).not.toBeInTheDocument();
    });
    expect(fake.transitionCalls).toEqual([]);

    await user.click(actionButton("Mark readmitted"));
    dialog = await screen.findByRole("dialog", {
      name: "Mark patient readmitted",
    });
    await user.click(
      within(dialog).getByRole("button", { name: "Mark readmitted" }),
    );

    await waitFor(() => {
      expect(dialog).not.toBeInTheDocument();
    });
    expect(fake.transitionCalls).toEqual([
      { ifMatch: '"case-1"', body: { action: "markReadmitted" } },
    ]);
    expect(within(caseHeader()).getByText("Readmitted")).toBeVisible();
    expect(
      screen.getByRole("region", { name: "Care plan progress" }),
    ).toHaveTextContent("Canceled plan");
    await expectToast("Case marked readmitted");
  });

  it("does not mention the plan when closing a case whose plan has ended", async () => {
    const plan = buildCarePlan({ status: "completed" });
    server.use(
      ...new CarePlanApiFake(
        buildCaseResponse({ carePlan: carePlanSummaryOf(plan) }),
        plan,
      ).handlers(),
    );
    const { user } = await renderOverview();

    await user.click(actionButton("Close case"));

    expect(
      await screen.findByRole("dialog", { name: "Close case" }),
    ).toHaveAccessibleDescription(
      "PT-900001. A closed case cannot be reopened.",
    );
  });

  it("reloads a case that changed elsewhere (412) and lets the user retry", async () => {
    const { fake, reads } = serve("onHold");
    const { user } = await renderOverview();
    fake.changeCaseElsewhere();

    await user.click(actionButton("Resume"));

    const title = await screen.findByText("The case changed");
    // A status, not an alert: the case is still there to retry on.
    expect(title.closest("[role=status]")).toHaveTextContent(
      /so your change was not made/,
    );
    await waitFor(() => {
      expect(reads.case).toBe(2);
    });
    expect(within(caseHeader()).getByText("On hold")).toBeVisible();

    await user.click(actionButton("Resume"));

    expect(await within(caseHeader()).findByText("Active")).toBeVisible();
    expect(fake.transitionCalls.map((call) => call.ifMatch)).toEqual([
      '"case-1"',
      '"case-2"',
    ]);
    expect(screen.queryByText("The case changed")).not.toBeInTheDocument();
  });

  it("closes the dialog of a refused change (409) and shows the problem details", async () => {
    const { fake } = serve("active");
    fake.respondToTransition = () =>
      problemResponse(409, {
        title: "Conflict",
        detail: `Case ${caseId(1)} is Closed; Close is not allowed in that status.`,
      });
    const { user } = await renderOverview();

    await perform(user, "close");

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent("Conflict (HTTP 409)");
    expect(alert).toHaveTextContent(
      `Case ${caseId(1)} is Closed; Close is not allowed in that status.`,
    );
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(within(caseHeader()).getByText("Active")).toBeVisible();

    await user.click(within(alert).getByRole("button", { name: "Dismiss" }));

    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("says which change is running and holds the other buttons until it settles", async () => {
    serve("onHold");
    let release: () => void = () => undefined;
    const released = new Promise<void>((resolve) => {
      release = resolve;
    });
    // Holds the change until the test releases it, then lets the fake answer.
    server.use(
      http.post("/api/care-management/v1/cases/:target", async () => {
        await released;
        return undefined;
      }),
    );
    const { user } = await renderOverview();

    await user.click(actionButton("Resume"));

    expect(
      await within(actionsRegion()).findByRole("button", { name: "Resuming…" }),
    ).toBeDisabled();
    expect(actionButton("Close case")).toBeDisabled();
    expect(actionButton("Mark readmitted")).toBeDisabled();

    release();

    expect(await within(caseHeader()).findByText("Active")).toBeVisible();
    expect(actionButton("Put on hold")).toBeEnabled();
  });
});
