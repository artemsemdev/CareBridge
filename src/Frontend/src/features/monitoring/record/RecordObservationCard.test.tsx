import { fireEvent, screen, waitFor, within } from "@testing-library/react";
import type { UserEvent } from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { caseId } from "@/features/care-management/testing/case-fixtures";
import { observationKeys } from "@/features/monitoring/api/observations";
import { recordObservationMessages } from "@/features/monitoring/record/record-observation-schema";
import { MonitoringApiFake } from "@/features/monitoring/testing/handlers";
import {
  catalogType,
  fixtureNow,
} from "@/features/monitoring/testing/observation-fixtures";
import { problemResponse } from "@/shared/api/testing/bff";
import { demoPersonas } from "@/shared/auth/demo-personas";
import { axe, server } from "@/test";
import { renderRoute } from "@/test/router";

// Recording a reading on a case's Observations tab (#74) through the app's router, against a stateful fake of the
// Monitoring API (testing/handlers.ts): the unit hint, client validation, the Idempotency-Key per submission, the API's
// field errors on the form, and what a recorded reading changes: the charts refetch, a toast, and the abnormal notice.

const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

function serve() {
  const fake = new MonitoringApiFake();
  server.use(...fake.handlers());
  return fake;
}

async function renderForm() {
  const result = renderRoute(`/cases/${caseId(1)}?tab=observations`, {
    user: demoPersonas.cora,
  });
  const form = await screen.findByRole(
    "form",
    { name: "Record a reading" },
    { timeout: 5_000 },
  );
  await screen.findByRole("figure", { name: "Heart rate (/min)" });
  return { ...result, form };
}

function fields(form: HTMLElement) {
  return {
    type: within(form).getByLabelText("Measurement"),
    value: within(form).getByLabelText("Value"),
    time: within(form).getByLabelText("Taken at (UTC)"),
    submit: within(form).getByRole("button", { name: "Record reading" }),
  };
}

async function record(
  user: UserEvent,
  form: HTMLElement,
  type: string,
  value: string,
) {
  const { type: select, value: input, submit } = fields(form);
  await user.selectOptions(select, type);
  await user.clear(input);
  await user.type(input, value);
  await user.click(submit);
}

/** A toast with this message shows. Sonner keeps its toasts across the tests of a file, some of them closing. */
async function expectToast(message: string) {
  await waitFor(() => {
    const visible = screen.getAllByText(message).filter((toast) => {
      try {
        expect(toast).toBeVisible();
        return true;
      } catch {
        return false;
      }
    });
    expect(visible).not.toHaveLength(0);
  });
}

/** The abnormal-reading notice: a status whose title starts "Abnormal reading". */
async function findAbnormalNotice(): Promise<HTMLElement> {
  const title = await screen.findByText(/^Abnormal reading: /);
  const notice = title.closest<HTMLElement>("[role=status]");
  if (notice === null) {
    throw new Error("The abnormal-reading notice is not a status.");
  }
  return notice;
}

describe("recording a reading", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(fixtureNow));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("offers the catalog's types and shows the chosen type's unit and plausible range", async () => {
    serve();
    const { user, form } = await renderForm();
    const { type, value, time } = fields(form);

    expect(
      within(type)
        .getAllByRole("option")
        .map((option) => option.textContent),
    ).toEqual([
      "Choose a type",
      "Heart rate",
      "Systolic blood pressure",
      "Diastolic blood pressure",
      "Oxygen saturation in Arterial blood by Pulse oximetry",
      "Body weight",
      "Glucose [Mass/volume] in Blood",
      "Body temperature",
    ]);
    expect(value).toHaveAccessibleDescription(
      "Choose the measurement first: its unit and plausible range follow.",
    );
    expect(time).toHaveValue("2026-12-03T10:00");
    expect(await axe(form)).toHaveNoViolations();

    await user.selectOptions(type, "Body temperature");

    expect(value).toHaveAccessibleDescription(
      "In Cel (UCUM), from 30 to 45, with at most 2 decimal places.",
    );
    expect(within(form).getByText("Cel")).toBeVisible();
  });

  it("checks the plausible range, the decimals and the time before sending anything", async () => {
    const fake = serve();
    const { user, form } = await renderForm();
    const { type, value, time, submit } = fields(form);

    await user.click(submit);

    expect(
      within(form).getByText(recordObservationMessages.codeRequired),
    ).toBeVisible();
    expect(type).toHaveFocus();

    await record(user, form, "Heart rate", "301");

    const implausible = recordObservationMessages.valueImplausible(
      catalogType("8867-4"),
    );
    expect(value).toHaveAccessibleDescription(
      `${implausible} In /min (UCUM), from 20 to 300, with at most 2 decimal places.`,
    );
    expect(value).toHaveAttribute("aria-invalid", "true");
    expect(value).toHaveFocus();

    // The range follows the type: 301 is a plausible glucose.
    await user.selectOptions(type, "Glucose [Mass/volume] in Blood");
    await waitFor(() => {
      expect(value).not.toHaveAttribute("aria-invalid");
    });

    await user.clear(value);
    await user.type(value, "72.555");
    await user.tab();
    expect(
      within(form).getByText(recordObservationMessages.valueDecimals),
    ).toBeVisible();

    await user.clear(value);
    await user.type(value, "120");
    fireEvent.change(time, { target: { value: "2026-12-03T10:06" } });
    await user.click(submit);

    expect(
      within(form).getByText(recordObservationMessages.effectiveAtFuture),
    ).toBeVisible();
    expect(time).toHaveFocus();
    expect(fake.recordCalls).toEqual([]);
  });

  it("records a reading with a fresh Idempotency-Key, refetches the charts and clears the form", async () => {
    const fake = serve();
    const { user, form, queryClient } = await renderForm();
    // The 48-hour charts are cached too: the new reading makes them stale as well.
    await user.click(screen.getByRole("button", { name: "48 hours" }));
    await screen.findByRole("img", {
      name: "Heart rate (/min)",
      description: /in the last 48 hours/,
    });
    await user.click(screen.getByRole("button", { name: "7 days" }));
    const reads = fake.listRequests.length;

    await record(user, form, "Heart rate", "72");

    await expectToast("Reading recorded");
    expect(fake.recordCalls).toHaveLength(1);
    const [first] = fake.recordCalls;
    expect(first?.body).toEqual({
      caseId: caseId(1),
      code: "8867-4",
      value: 72,
      unit: "/min",
      effectiveAt: "2026-12-03T10:00:00.000Z",
      source: "manual",
    });
    expect(first?.idempotencyKey).toMatch(uuid);
    // The open chart refetched before the form cleared, and shows the reading; the other range is stale.
    expect(fake.listRequests.length).toBe(reads + 1);
    expect(
      screen.getByRole("img", { name: "Heart rate (/min)" }),
    ).toHaveAccessibleDescription(
      /^Latest: 72 \/min on 3 Dec 2026, 10:00 UTC\. 8 readings/,
    );
    expect(
      queryClient.getQueryState(
        observationKeys.list({ caseId: caseId(1), range: "48h" }),
      )?.isInvalidated,
    ).toBe(true);
    const { type, value } = fields(form);
    expect(value).toHaveValue("");
    expect(type).toHaveValue("");
    // A normal reading: no notice.
    expect(screen.queryByText(/^Abnormal reading: /)).not.toBeInTheDocument();

    // The same values again are a new reading, with a new key.
    await record(user, form, "Heart rate", "72");

    await waitFor(() => {
      expect(fake.recordCalls).toHaveLength(2);
    });
    expect(fake.recordCalls[1]?.idempotencyKey).toMatch(uuid);
    expect(fake.recordCalls[1]?.idempotencyKey).not.toBe(first?.idempotencyKey);
  });

  it("reuses the Idempotency-Key when the user retries a failed submission", async () => {
    const fake = serve();
    fake.respondToRecord = (call) =>
      fake.recordCalls.indexOf(call) === 0
        ? problemResponse(503, { title: "Service Unavailable" })
        : undefined;
    const { user, form } = await renderForm();

    await record(user, form, "Systolic blood pressure", "128");

    const alert = await within(form).findByRole("alert");
    expect(alert).toHaveTextContent("The reading was not recorded");
    expect(alert).toHaveTextContent("Try again in a moment.");

    await user.click(fields(form).submit);

    await expectToast("Reading recorded");
    expect(fake.recordCalls).toHaveLength(2);
    expect(fake.recordCalls[1]?.idempotencyKey).toBe(
      fake.recordCalls[0]?.idempotencyKey,
    );
    // Stored once: the retry did not add a second reading.
    expect(
      fake.readings.filter(
        (reading) => reading.code === "8480-6" && reading.source === "manual",
      ),
    ).toHaveLength(1);
  });

  it("shows the API's field errors on their fields, and the others above the button", async () => {
    const fake = serve();
    fake.respondToRecord = () =>
      problemResponse(400, {
        title: "One or more validation errors occurred.",
        errors: {
          value: ["The value is not a plausible Heart rate."],
          effectiveAt: ["The effective time cannot be in the future."],
          unit: ["Heart rate is recorded in /min (UCUM)."],
        },
      });
    const { user, form } = await renderForm();

    await record(user, form, "Heart rate", "72");

    const { value, time } = fields(form);
    expect(
      await within(form).findByText("The value is not a plausible Heart rate."),
    ).toBeVisible();
    expect(value).toHaveFocus();
    expect(value).toHaveAttribute("aria-invalid", "true");
    expect(time).toHaveAccessibleDescription(
      /^The effective time cannot be in the future\./,
    );
    expect(within(form).getByRole("alert")).toHaveTextContent(
      "Heart rate is recorded in /min (UCUM).",
    );
  });

  it("flags an abnormal reading at once, and the chart and table show it highlighted", async () => {
    const fake = serve();
    const { user, form } = await renderForm();

    await record(user, form, "Heart rate", "135");

    const notice = await findAbnormalNotice();
    expect(notice).toHaveTextContent(/^Abnormal reading: high/);
    expect(notice).toHaveTextContent(
      "Heart rate 135 /min on 3 Dec 2026, 10:00 UTC is above 120 /min.",
    );
    expect(notice).toHaveTextContent("HighHigh heart rate");
    expect(await axe(notice)).toHaveNoViolations();

    const chart = screen.getByRole("figure", { name: "Heart rate (/min)" });
    expect(
      within(chart).getByRole("img", { name: "Heart rate (/min)" }),
    ).toHaveAccessibleDescription(
      "Latest: 135 /min on 3 Dec 2026, 10:00 UTC (high). 8 readings in the last 7 days, from 74 to 135 /min. 2 abnormal: 2 high.",
    );
    expect(
      chart.querySelectorAll('svg[role=img] [data-severity="high"]'),
    ).toHaveLength(2);
    await user.click(
      within(chart).getByRole("button", { name: /^Show table/ }),
    );
    const [, newest] = within(within(chart).getByRole("table")).getAllByRole(
      "row",
    );
    expect(newest).toHaveTextContent(
      "3 Dec 2026, 10:00 UTC135 /minHighHigh heart rateEntered by hand",
    );
    expect(newest).toHaveAttribute("data-severity", "high");
    expect(fake.recordCalls).toHaveLength(1);

    await user.click(within(notice).getByRole("button", { name: "Dismiss" }));

    expect(notice).not.toBeInTheDocument();
  });
});
