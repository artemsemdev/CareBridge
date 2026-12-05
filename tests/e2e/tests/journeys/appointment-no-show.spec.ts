import { randomUUID } from "node:crypto";
import { waitForCaseRecords } from "../../support/audit.ts";
import { openCase } from "../../support/care-management.ts";
import {
  bookAppointment,
  proposeAppointment,
} from "../../support/coordination.ts";
import { expect, test } from "../../support/fixtures.ts";
import { AppointmentsTab } from "../../support/pages/appointments-tab.ts";
import { TimelineTab } from "../../support/pages/timeline-tab.ts";

// Journey 4 of #90: appointment no-show. Cora marks a booked follow-up visit a no-show once its start has passed;
// Coordination records the miss and publishes appointment-missed (reason no-show) through its outbox, and the event
// reaches the case's timeline (Insights) and the audit trail (Audit).
//
// The journey stops there: no context turns appointment-missed into a notification yet. The event contract policy
// names Notifications as a consumer of appointment-missed, but Notifications consumes only monitoring's alert-raised
// and alert-escalated (src/Contexts/Notifications/README.md). When it does, this journey asserts Cora's notification.
//
// The appointment is seeded through the API to start a few seconds from now and booked at once: the API books only an
// appointment whose start is still ahead, the form takes whole minutes, and the SPA offers "Mark no-show" only once the
// start has passed. Not @smoke: it waits for Insights and Audit and needs the setup project's saved sessions.

const appointmentMissed = "carebridge.coordination.appointment-missed";

test.describe("journey 4: appointment no-show", () => {
  test.use({ persona: "cora" });

  test("Cora marks a booked appointment a no-show, and the miss reaches the timeline and the audit trail", async ({
    page,
    seed,
    seedAs,
    axe,
  }) => {
    test.slow();
    const opened = await openCase(seed);
    // Synthetic, and unique to the test, so the list item is found by it.
    const location = `Clinic room ${randomUUID().slice(0, 8)}`;
    const appointment = await proposeAppointment(seed, opened.id, {
      startsInSeconds: 5,
      location,
    });
    await bookAppointment(seed, appointment);
    const appointments = new AppointmentsTab(page, axe);
    const timeline = new TimelineTab(page, axe);

    await test.step("once its start has passed, Cora marks the booked appointment a no-show", async () => {
      await page.goto(`/cases/${opened.id}?tab=appointments`);
      await appointments.expectOpen(opened.id);
      const item = appointments.item(location);
      await expect(item).toContainText("Booked");
      await appointments.waitForAction(item, "Mark no-show");
      await appointments.act(
        item,
        "Mark no-show",
        "Marked a no-show",
        "No-show",
      );
      await expect(item).toContainText("Missed: the patient did not come");
      // A no-show is closed: no action is left.
      await expect(item.getByRole("button")).toHaveCount(0);
      await axe.check(page);
    });

    await test.step("Insights puts the missed appointment on the case's timeline", async () => {
      await timeline.goto(opened.id);
      const missed = await timeline.waitForEntry(
        /appointment missed \(no-show\)/,
      );
      await expect(missed).toHaveAttribute("data-category", "appointment");
    });

    await test.step("the audit trail records the miss", async () => {
      const records = await waitForCaseRecords(await seedAs("ava"), opened.id, [
        appointmentMissed,
      ]);
      expect(
        records.filter((record) => record.eventType === appointmentMissed),
      ).toHaveLength(1);
    });
  });
});
