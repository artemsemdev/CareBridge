import { screen, waitFor, within } from "@testing-library/react";
import type { UserEvent } from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { caseKeys } from "@/features/care-management/api/cases";
import {
  openCaseMessages,
  toIsoDate,
} from "@/features/care-management/intake/open-case-schema";
import { caseId } from "@/features/care-management/testing/case-fixtures";
import {
  caseDetailHandler,
  openCaseHandler,
} from "@/features/care-management/testing/handlers";
import type { OpenCaseCall } from "@/features/care-management/testing/handlers";
import { problemResponse } from "@/shared/api/testing/bff";
import { demoPersonas } from "@/shared/auth/demo-personas";
import { axe, server } from "@/test";
import { renderRoute } from "@/test/router";

// The intake form in its sheet on /cases, through the app's router: client validation, the API's field errors, the
// Idempotency-Key, and the navigation to the new case.

const today = toIsoDate(new Date());

async function openIntake() {
  const result = renderRoute("/cases", { user: demoPersonas.cora });
  await screen.findByRole("heading", { level: 1, name: "Cases" });
  await result.user.click(screen.getByRole("button", { name: "New case" }));
  const dialog = await screen.findByRole("dialog", { name: "New case" });
  return { ...result, dialog };
}

async function fillIn(
  user: UserEvent,
  dialog: HTMLElement,
  values: {
    patientRef?: string;
    primaryDiagnosis?: string;
    dischargeDate?: string;
  },
) {
  const fields = {
    patientRef: within(dialog).getByLabelText("Patient reference"),
    primaryDiagnosis: within(dialog).getByLabelText("Primary diagnosis"),
    dischargeDate: within(dialog).getByLabelText("Discharge date"),
  };
  for (const [name, value] of Object.entries(values)) {
    const field = fields[name as keyof typeof fields];
    await user.clear(field);
    await user.type(field, value);
  }
}

function submitButton(dialog: HTMLElement) {
  return within(dialog).getByRole("button", { name: "Open case" });
}

describe("the intake form", () => {
  it("opens in a sheet, labelled and described, and closes with Escape", async () => {
    const { dialog, user } = await openIntake();

    expect(within(dialog).getByLabelText("Patient reference")).toHaveFocus();
    expect(
      within(dialog).getByLabelText("Primary diagnosis"),
    ).toHaveAccessibleDescription(
      "An ICD-10-CM code, for example I50.9. It selects the care plan.",
    );
    expect(within(dialog).getByLabelText("Discharge date")).toHaveAttribute(
      "max",
      today,
    );
    expect(await axe(dialog)).toHaveNoViolations();

    await user.keyboard("{Escape}");
    await waitFor(() => {
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    });
    expect(screen.getByRole("button", { name: "New case" })).toHaveFocus();
  });

  it("checks every field before sending anything", async () => {
    const calls: OpenCaseCall[] = [];
    server.use(openCaseHandler(calls));
    const { dialog, user } = await openIntake();

    await user.click(submitButton(dialog));

    const patientRef = within(dialog).getByLabelText("Patient reference");
    await waitFor(() => {
      expect(patientRef).toHaveAttribute("aria-invalid", "true");
    });
    expect(patientRef).toHaveFocus();
    // The error, then the hint.
    expect(patientRef).toHaveAccessibleDescription(
      `${openCaseMessages.patientRefRequired} The synthetic reference: PT- and 6 to 10 digits, for example PT-000123.`,
    );
    expect(
      within(dialog).getByText(openCaseMessages.diagnosisRequired),
    ).toBeVisible();
    expect(
      within(dialog).getByText(openCaseMessages.dischargeDateRequired),
    ).toBeVisible();
    expect(calls).toHaveLength(0);
    expect(await axe(dialog)).toHaveNoViolations();
  });

  it("checks a field's format when it loses focus", async () => {
    const { dialog, user } = await openIntake();

    await fillIn(user, dialog, {
      patientRef: "PT-123",
      primaryDiagnosis: "heart",
    });
    await user.tab();

    expect(
      await within(dialog).findByText(openCaseMessages.patientRefFormat),
    ).toBeVisible();
    expect(
      await within(dialog).findByText(openCaseMessages.diagnosisFormat),
    ).toBeVisible();
  });

  it("shows the API's field errors on their fields", async () => {
    server.use(
      openCaseHandler([], () =>
        problemResponse(400, {
          title: "One or more validation errors occurred.",
          errors: {
            primaryDiagnosis: ["The diagnosis is not accepted."],
            dischargeDate: ["The discharge date cannot be in the future."],
          },
        }),
      ),
    );
    const { dialog, user } = await openIntake();
    await fillIn(user, dialog, {
      patientRef: "PT-000123",
      primaryDiagnosis: "I50.9",
      dischargeDate: today,
    });

    await user.click(submitButton(dialog));

    const diagnosis = within(dialog).getByLabelText("Primary diagnosis");
    await waitFor(() => {
      expect(diagnosis).toHaveAttribute("aria-invalid", "true");
    });
    expect(diagnosis).toHaveAccessibleDescription(
      "The diagnosis is not accepted. An ICD-10-CM code, for example I50.9. It selects the care plan.",
    );
    // The first wrong field gets the focus.
    expect(diagnosis).toHaveFocus();
    expect(within(dialog).getByLabelText("Discharge date")).toHaveAttribute(
      "aria-invalid",
      "true",
    );
    expect(
      within(dialog).getByLabelText("Patient reference"),
    ).not.toHaveAttribute("aria-invalid");
    expect(within(dialog).queryByRole("alert")).not.toBeInTheDocument();
  });

  it("reuses the Idempotency-Key when the same submission is retried, and not for new values", async () => {
    const calls: OpenCaseCall[] = [];
    let failures = 2;
    server.use(
      openCaseHandler(calls, () => {
        if (failures > 0) {
          failures -= 1;
          return problemResponse(503, { title: "Service Unavailable" });
        }
        return undefined;
      }),
    );
    const { dialog, user, router } = await openIntake();
    await fillIn(user, dialog, {
      patientRef: "PT-000123",
      primaryDiagnosis: "I50.9",
      dischargeDate: today,
    });

    await user.click(submitButton(dialog));
    const alert = await within(dialog).findByRole("alert");
    expect(alert).toHaveTextContent("The case was not opened");
    expect(alert).toHaveTextContent("Try again in a moment.");

    // The same values again: the same submission, the same key.
    await user.click(submitButton(dialog));
    await waitFor(() => {
      expect(calls).toHaveLength(2);
    });
    expect(calls[1]?.idempotencyKey).toBe(calls[0]?.idempotencyKey);
    expect(calls[0]?.idempotencyKey).toMatch(/^[0-9a-f-]{36}$/);

    // Other values: a new submission, a new key.
    await fillIn(user, dialog, { patientRef: "PT-000124" });
    await user.click(submitButton(dialog));

    await waitFor(() => {
      expect(router.state.location.pathname).toMatch(/^\/cases\/[0-9a-f-]+$/);
    });
    expect(calls).toHaveLength(3);
    expect(calls[2]?.idempotencyKey).not.toBe(calls[0]?.idempotencyKey);
    expect(calls[2]?.body).toEqual({
      patientRef: "PT-000124",
      primaryDiagnosis: "I50.9",
      dischargeDate: today,
    });
  });

  it("opens the case and goes to it, showing the activated plan from the API's answer", async () => {
    const calls: OpenCaseCall[] = [];
    // No case can be read: the page shows the case from the intake's answer, without another request.
    server.use(openCaseHandler(calls), caseDetailHandler([]));
    const { dialog, user, router, queryClient, container } = await openIntake();
    await fillIn(user, dialog, {
      patientRef: " pt-000777",
      primaryDiagnosis: "i509",
      dischargeDate: today,
    });

    await user.click(submitButton(dialog));

    expect(
      await screen.findByRole("heading", { level: 1, name: "PT-000777" }),
    ).toBeVisible();
    expect(router.state.location.pathname).toBe(`/cases/${caseId(99)}`);
    // The request was normalized as the API normalizes it.
    expect(calls[0]?.body).toEqual({
      patientRef: "PT-000777",
      primaryDiagnosis: "I50.9",
      dischargeDate: today,
    });
    expect(queryClient.getQueryData(caseKeys.detail(caseId(99)))).toMatchObject(
      { data: { patientRef: "PT-000777" }, etag: '"1"' },
    );
    expect(screen.getByText("heart-failure")).toBeVisible();
    const plan = screen.getByRole("region", { name: "Care plan progress" });
    expect(plan).toHaveTextContent("Active plan");
    expect(plan).toHaveTextContent("0 of 3 milestones resolved");
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(await screen.findByText("Case opened for PT-000777")).toBeVisible();
    expect(await axe(container)).toHaveNoViolations();
  });

  it("closes with Cancel and starts empty again", async () => {
    const { dialog, user } = await openIntake();
    await fillIn(user, dialog, { patientRef: "PT-000123" });

    await user.click(within(dialog).getByRole("button", { name: "Cancel" }));
    await waitFor(() => {
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    });
    await user.click(screen.getByRole("button", { name: "New case" }));

    const reopened = await screen.findByRole("dialog", { name: "New case" });
    expect(within(reopened).getByLabelText("Patient reference")).toHaveValue(
      "",
    );
  });
});
