import { screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  appointmentId,
  sampleAppointments,
} from "@/features/coordination/testing/appointment-fixtures";
import { AppointmentApiFake } from "@/features/coordination/testing/appointment-handlers";
import {
  sampleTasks,
  taskFixtureCaseId,
  taskFixtureNow,
  taskId,
} from "@/features/coordination/testing/task-fixtures";
import { TaskApiFake } from "@/features/coordination/testing/task-handlers";
import { demoPersonas } from "@/shared/auth/demo-personas";
import type { CurrentUser } from "@/shared/auth/types";
import { axe, server } from "@/test";
import { renderRoute } from "@/test/router";

// The case page's Appointments and Tasks tabs (#82) through the app's router, against the appointment and task API
// fakes with their own state machines and ETags: the list and what needs attention, proposing (with its checks and an
// Idempotency-Key), booking, completing, canceling and a no-show with If-Match, a colleague's change in between, and
// who may do what.

function serve(fake = new AppointmentApiFake(sampleAppointments)) {
  server.use(...fake.handlers());
  return fake;
}

async function renderTab(
  tab: "appointments" | "tasks" = "appointments",
  user: CurrentUser = demoPersonas.cora,
) {
  const result = renderRoute(`/cases/${taskFixtureCaseId}?tab=${tab}`, {
    user,
  });
  await screen.findByRole(
    "heading",
    { level: 1, name: "PT-900001" },
    { timeout: 5_000 },
  );
  return result;
}

function item(id: string): HTMLElement {
  const found = document.querySelector<HTMLElement>(
    `li[data-appointment-id="${id}"]`,
  );
  if (found === null) {
    throw new Error(`No appointment ${id}`);
  }
  return found;
}

async function items(): Promise<string[]> {
  await screen.findAllByRole("heading", { level: 3 });
  return [
    ...document.querySelectorAll<HTMLElement>("li[data-appointment-id]"),
  ].map((element) => element.dataset.appointmentId ?? "");
}

describe("the Appointments tab", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(taskFixtureNow));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("lists the case's appointments in start order and marks the missed one", async () => {
    const fake = serve();
    const { container } = await renderTab();

    expect(await items()).toEqual([
      appointmentId(2),
      appointmentId(1),
      appointmentId(3),
      appointmentId(4),
    ]);
    expect(fake.listRequests.at(-1)?.searchParams.get("caseId")).toBe(
      taskFixtureCaseId,
    );
    expect(item(appointmentId(1))).toHaveAttribute("data-attention", "overdue");
    expect(item(appointmentId(1))).toHaveTextContent(
      "Needs attention: Missed: nobody completed it, overdue by 2 h",
    );
    expect(item(appointmentId(3))).toHaveTextContent(
      "Fulfils: Cardiology or primary care follow-up appointment",
    );
    expect(item(appointmentId(4))).toHaveTextContent("No location yet");
    expect(await axe(container)).toHaveNoViolations();
  });

  it("offers each status its actions, and says why a past proposal cannot be booked", async () => {
    serve(
      new AppointmentApiFake([
        ...sampleAppointments,
        {
          ...(sampleAppointments[3] ?? sampleAppointments[0]),
          id: appointmentId(5),
          scheduledAt: "2026-12-02T09:00:00.000Z",
        } as (typeof sampleAppointments)[number],
      ]),
    );
    await renderTab();
    await items();

    const names = (id: string) =>
      within(item(id))
        .queryAllByRole("button")
        .map((button) => button.textContent);
    expect(names(appointmentId(1))).toEqual([
      "Complete",
      "Mark no-show",
      "Cancel appointment",
    ]);
    expect(names(appointmentId(2))).toEqual([]);
    // Booked for tomorrow: it has not started, so it cannot be a no-show yet.
    expect(names(appointmentId(3))).toEqual(["Complete", "Cancel appointment"]);
    expect(names(appointmentId(4))).toEqual(["Book", "Cancel appointment"]);
    expect(names(appointmentId(5))).toEqual(["Cancel appointment"]);
    expect(item(appointmentId(5))).toHaveTextContent(
      "Its start has passed, so it cannot be booked: cancel it and propose a new time.",
    );
    expect(item(appointmentId(5))).toHaveTextContent(
      "Never booked, and its start has passed",
    );
  });

  it.each([
    ["Book", appointmentId(4), "booked"],
    ["Complete", appointmentId(1), "completed"],
    ["Cancel appointment", appointmentId(3), "canceled"],
    ["Mark no-show", appointmentId(1), "noShow"],
  ])(
    "%s sends the appointment's version and shows the new status",
    async (label, id, status) => {
      const fake = serve();
      const { user } = await renderTab();
      await items();

      await user.click(
        within(item(id)).getByRole("button", {
          name: new RegExp(`^${label}:`),
        }),
      );

      await waitFor(() => {
        expect(fake.get(id)?.status).toBe(status);
      });
      expect(fake.calls.at(-1)).toMatchObject({ id, ifMatch: '"1"' });
      await waitFor(() => {
        expect(
          within(item(id)).queryByRole("button", {
            name: new RegExp(`^${label}:`),
          }),
        ).not.toBeInTheDocument();
      });
    },
  );

  it("shows a no-show as missed", async () => {
    const fake = serve();
    const { user } = await renderTab();
    await items();

    await user.click(
      within(item(appointmentId(1))).getByRole("button", {
        name: /^Mark no-show:/,
      }),
    );

    await waitFor(() => {
      expect(item(appointmentId(1))).toHaveAttribute(
        "data-attention",
        "missed",
      );
    });
    expect(item(appointmentId(1))).toHaveTextContent(
      "Missed: the patient did not come",
    );
    expect(fake.get(appointmentId(1))?.missedReason).toBe("notCompleted");
  });

  it("says so and refreshes when the appointment changed elsewhere (412)", async () => {
    const fake = serve();
    const { user } = await renderTab();
    await items();
    fake.changeElsewhere(appointmentId(4), { location: "Telehealth" });

    await user.click(
      within(item(appointmentId(4))).getByRole("button", { name: /^Book:/ }),
    );

    expect(await screen.findByText("The appointment changed")).toBeVisible();
    await waitFor(() => {
      expect(item(appointmentId(4))).toHaveTextContent("Telehealth");
    });
    expect(fake.get(appointmentId(4))?.status).toBe("proposed");
  });

  it("says clearly when the change is no longer allowed (409)", async () => {
    const fake = serve();
    const { user } = await renderTab();
    await items();
    const appointment = fake.get(appointmentId(4));
    if (appointment !== undefined) {
      appointment.status = "canceled";
    }

    await user.click(
      within(item(appointmentId(4))).getByRole("button", { name: /^Book:/ }),
    );

    expect(await screen.findByText("The change was not allowed")).toBeVisible();
  });

  it("proposes an appointment for a milestone, with an Idempotency-Key", async () => {
    const fake = serve(new AppointmentApiFake([]));
    const { user } = await renderTab();
    expect(
      await screen.findByRole("heading", { name: "No appointments" }),
    ).toBeVisible();

    await user.click(
      screen.getByRole("button", { name: "Propose appointment" }),
    );
    const form = screen.getByRole("form", { name: "Propose an appointment" });
    await user.selectOptions(within(form).getByLabelText("Type"), "labWork");
    await user.type(
      within(form).getByLabelText("Location (optional)"),
      "  Lab, ground floor ",
    );
    await user.selectOptions(
      within(form).getByLabelText("Care-plan milestone (optional)"),
      "Daily weight log reviewed",
    );
    await user.click(
      within(form).getByRole("button", { name: "Propose appointment" }),
    );

    await waitFor(() => {
      expect(fake.createCalls).toHaveLength(1);
    });
    expect(fake.createCalls[0]?.idempotencyKey).toMatch(/^[0-9a-f-]{36}$/);
    expect(fake.createCalls[0]?.body).toEqual({
      caseId: taskFixtureCaseId,
      type: "labWork",
      scheduledAt: "2026-12-04T10:00:00.000Z",
      durationMinutes: 30,
      location: "Lab, ground floor",
      milestoneId: "019ae0d4-0000-7000-a000-000000000003",
    });
    expect(
      await screen.findByRole("button", { name: /^Book: Lab work on/ }),
    ).toBeVisible();
    expect(
      screen.queryByRole("form", { name: "Propose an appointment" }),
    ).not.toBeInTheDocument();
  });

  it("checks the form before sending it", async () => {
    const fake = serve(new AppointmentApiFake([]));
    const { user } = await renderTab();
    await user.click(
      await screen.findByRole("button", { name: "Propose appointment" }),
    );
    const form = screen.getByRole("form", { name: "Propose an appointment" });
    const start = within(form).getByLabelText("Starts at (UTC)");
    await user.clear(start);
    await user.type(start, "2026-12-03T09:00");
    const duration = within(form).getByLabelText("Duration (minutes)");
    await user.clear(duration);
    await user.type(duration, "600");
    await user.type(
      within(form).getByLabelText("Location (optional)"),
      "x".repeat(201),
    );

    await user.click(
      within(form).getByRole("button", { name: "Propose appointment" }),
    );

    expect(start).toHaveAccessibleDescription(
      /^The start must be in the future\./,
    );
    expect(start).toHaveFocus();
    expect(duration).toHaveAccessibleDescription(
      /^The duration is 5 to 480 minutes/,
    );
    expect(
      within(form).getByLabelText("Location (optional)"),
    ).toHaveAccessibleDescription(/^The location is at most 200 characters\./);
    expect(fake.createCalls).toHaveLength(0);
  });

  it("shows Dr. Lee the appointments without the actions", async () => {
    serve();
    await renderTab("appointments", demoPersonas.drLee);
    await items();

    expect(
      screen.queryByRole("button", { name: "Propose appointment" }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: /^(Book|Complete|Cancel)/ }),
    ).not.toBeInTheDocument();
  });
});

describe("the Tasks tab", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(taskFixtureNow));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("lists the case's open tasks, each linking to the work queue's drawer", async () => {
    const fake = new TaskApiFake(sampleTasks);
    server.use(...fake.handlers());
    const { container } = await renderTab("tasks");

    const link = await screen.findByRole("link", {
      name: "Follow up on missed milestone",
    });
    expect(link).toHaveAttribute(
      "href",
      `/tasks?view=team&caseId=${taskFixtureCaseId}&task=${taskId(3)}`,
    );
    expect(document.querySelectorAll("li[data-task-id]")).toHaveLength(5);
    const query = fake.listRequests.at(-1)?.searchParams;
    expect(query?.get("caseId")).toBe(taskFixtureCaseId);
    expect(query?.getAll("status")).toEqual(["open", "inProgress", "deferred"]);
    expect(
      screen.getByRole("link", { name: "Open in the work queue" }),
    ).toHaveAttribute("href", `/tasks?view=team&caseId=${taskFixtureCaseId}`);
    expect(await axe(container)).toHaveNoViolations();
  });

  it("says when the case has no open tasks", async () => {
    await renderTab("tasks");

    expect(
      await screen.findByRole("heading", { name: "No open tasks" }),
    ).toBeVisible();
  });

  it("is not listed without coordination.read, and a link to it opens the Overview", async () => {
    const reader: CurrentUser = {
      ...demoPersonas.drLee,
      permissions: demoPersonas.drLee.permissions.filter(
        (permission) => permission !== "coordination.read",
      ),
    };
    await renderTab("tasks", reader);

    expect(
      screen.queryByRole("tab", { name: "Tasks" }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole("tab", { name: "Appointments" }),
    ).not.toBeInTheDocument();
    expect(screen.getByRole("tab", { name: "Overview" })).toHaveAttribute(
      "aria-selected",
      "true",
    );
  });
});
