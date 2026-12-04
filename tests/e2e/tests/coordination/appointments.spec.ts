import { randomUUID } from "node:crypto";
import { openCase } from "../../support/care-management.ts";
import { expect, test } from "../../support/fixtures.ts";
import { AppointmentsTab } from "../../support/pages/appointments-tab.ts";
import { CaseDetailPage } from "../../support/pages/cases-page.ts";

// Appointments on the case page (#78, #82): Cora proposes a follow-up visit through the form, books it and completes
// it, each change sent with the appointment's ETag through the BFF. Each test opens its own case.
//
// Not @smoke: it needs the saved session of the setup project.

test.describe("appointments as a coordinator", () => {
  test.use({ persona: "cora" });

  test("Cora proposes an appointment on the case, books it and completes it", async ({
    page,
    seed,
    axe,
  }) => {
    const opened = await openCase(seed);
    const detail = new CaseDetailPage(page, axe);
    const appointments = new AppointmentsTab(page, axe);
    // Synthetic, and unique to the test, so the item is found by it.
    const location = `Clinic room ${randomUUID().slice(0, 8)}`;

    await page.goto(`/cases/${opened.id}`);
    await detail.openTab("Appointments");
    await appointments.expectOpen(opened.id);

    const item = await appointments.propose({
      type: "Follow-up visit",
      location,
    });
    await expect(item.getByRole("heading", { level: 3 })).toHaveText(
      "Follow-up visit",
    );

    await appointments.act(item, "Book", "Appointment booked", "Booked");
    await appointments.act(
      item,
      "Complete",
      "Appointment completed",
      "Completed",
    );
    // A completed appointment takes no action.
    await expect(item.getByRole("button")).toHaveCount(0);
    await axe.check(page);
  });
});
