import { randomUUID } from "node:crypto";
import { waitForCaseRecords } from "../../support/audit.ts";
import { openCase } from "../../support/care-management.ts";
import {
  bookAppointment,
  proposeAppointment,
} from "../../support/coordination.ts";
import { expect, test } from "../../support/fixtures.ts";
import { AppointmentsTab } from "../../support/pages/appointments-tab.ts";
import { NotificationCenter } from "../../support/pages/notification-center.ts";
import { TimelineTab } from "../../support/pages/timeline-tab.ts";

// Journey 4 of #90: appointment no-show. Cora marks a booked follow-up visit a no-show once its start has passed;
// Coordination records the miss and publishes appointment-missed (reason no-show) through its outbox. Notifications
// consumes it through its own subscription and tells the case's coordinator in the app (#269): exactly one notification
// arrives in Cora's notification center (her inbox and the header's bell), and it links to the case's Appointments tab.
// The event also reaches the case's timeline (Insights) and the audit trail (Audit).
//
// The appointment is seeded through the API to start a few seconds from now and booked at once: the API books only an
// appointment whose start is still ahead, the form takes whole minutes, and the SPA offers "Mark no-show" only once the
// start has passed. Not @smoke: it waits for Insights and Audit and needs the setup project's saved sessions.

const appointmentMissed = "carebridge.coordination.appointment-missed";

test.describe("journey 4: appointment no-show", () => {
  test.use({ persona: "cora" });

  test("Cora marks a booked appointment a no-show, is notified in the app, and the miss reaches the timeline and the audit trail", async ({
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
    const center = new NotificationCenter(page, axe);
    const subject = `[CareBridge] Missed follow-up visit on case ${opened.id}`;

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

    await test.step("Notifications tells Cora: one notification in her inbox and under the bell, linking to the appointments", async () => {
      // Notifications consumes appointment-missed asynchronously; the open inbox refreshes on the live push, without a
      // reload. Other tests notify Cora too, so the entry is found by its case.
      await center.gotoInbox(true);
      const entry = center.entry(center.main, opened.id);
      await expect(entry).toHaveCount(1, { timeout: 60_000 });
      await expect(entry).toContainText("Appointment missed");
      await expect(entry).toContainText(subject);
      await expect(entry).toContainText("the patient did not come");
      await expect(entry.getByRole("link", { name: subject })).toHaveAttribute(
        "href",
        `/cases/${opened.id}?tab=appointments`,
      );

      // The bell counts it and its panel lists it; following it marks it read and opens the case's appointments.
      await center.expectUnread();
      await center.openPanel();
      const inPanel = center.entry(center.panel, opened.id);
      await expect(inPanel).toHaveCount(1);
      await inPanel.getByRole("link", { name: subject }).click();
      await appointments.expectOpen(opened.id);
      await expect(appointments.item(location)).toContainText("No-show");

      // Read now, and still the only notification of the case.
      await center.gotoInbox();
      await expect(entry).toHaveCount(1);
      await expect(entry).not.toHaveAttribute("data-unread");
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
