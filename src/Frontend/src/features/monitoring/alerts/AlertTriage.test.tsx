import { screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  alertId,
  manyAlerts,
  sampleAlerts,
} from "@/features/monitoring/testing/alert-fixtures";
import {
  characterShortcutsEnabled,
  setCharacterShortcutsEnabled,
} from "@/features/monitoring/alerts/shortcut-preference";
import { AlertApiFake } from "@/features/monitoring/testing/alert-handlers";
import {
  fixtureCaseId,
  fixtureNow,
} from "@/features/monitoring/testing/observation-fixtures";
import { demoPersonas } from "@/shared/auth/demo-personas";
import type { CurrentUser } from "@/shared/auth/types";
import { axe, server } from "@/test";
import { renderRoute } from "@/test/router";

// Triaging the alert queue (/alerts, #75) through the app's router, against the alert API fake: acknowledging one alert
// or a selection (with each alert's outcome), resolving with a note, a colleague's change in between (412, 409), and
// the keyboard: every shortcut, none while typing, and triaging ten alerts without the mouse.

function serve(fake = new AlertApiFake(sampleAlerts)) {
  server.use(...fake.handlers());
  return fake;
}

async function renderQueue(user: CurrentUser = demoPersonas.cora) {
  const result = renderRoute("/alerts", { user });
  await screen.findByRole(
    "heading",
    { level: 1, name: "Alerts" },
    { timeout: 5_000 },
  );
  await screen.findByRole("table", { name: /^Alerts, most severe first/ });
  return result;
}

function row(id: string): HTMLElement {
  const found = document.querySelector<HTMLElement>(
    `tr[data-alert-id="${id}"]`,
  );
  if (found === null) {
    throw new Error(`No row for alert ${id}`);
  }
  return found;
}

function rowStatus(id: string) {
  return within(row(id)).getAllByRole("cell")[3]?.textContent;
}

describe("triaging the alert queue", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(fixtureNow));
  });

  afterEach(() => {
    vi.useRealTimers();
    setCharacterShortcutsEnabled(true);
  });

  it("acknowledges one alert with its version, and reads the queue again", async () => {
    const fake = serve();
    const { user } = await renderQueue();

    await user.click(
      within(row(alertId(3))).getByRole("button", {
        name: "Acknowledge: High systolic blood pressure",
      }),
    );

    expect((await screen.findAllByText("Alert acknowledged"))[0]).toBeVisible();
    expect(fake.acknowledgeCalls).toEqual([{ id: alertId(3), ifMatch: '"1"' }]);
    await waitFor(() => {
      expect(rowStatus(alertId(3))).toContain("Acknowledged");
    });
    expect(
      within(row(alertId(3))).queryByRole("button", { name: /^Acknowledge:/ }),
    ).not.toBeInTheDocument();
  });

  it("acknowledges a selection in one batch and reports each alert's outcome", async () => {
    const fake = serve();
    const { user } = await renderQueue();
    // After the queue was read, one alert is no longer open at the version the queue holds (a conflict), and another
    // changed (a new version).
    Object.assign(fake.get(alertId(5)) ?? {}, { status: "acknowledged" });
    fake.changeElsewhere(alertId(6));

    for (const n of [2, 3, 5, 6]) {
      await user.click(within(row(alertId(n))).getByRole("checkbox"));
    }
    const bar = screen.getByRole("region", { name: "Selected alerts" });
    expect(bar).toHaveTextContent("4 alerts selected");
    await user.click(
      within(bar).getByRole("button", { name: /Acknowledge selected/ }),
    );

    const notice = await screen.findByText(
      "2 acknowledged, 1 changed elsewhere, 1 already handled — refreshed",
    );
    const status = notice.closest<HTMLElement>("[role=status]");
    if (status === null) {
      throw new Error("The batch notice is not a status.");
    }
    expect(
      within(status)
        .getAllByRole("listitem")
        .map((item) => item.textContent),
    ).toEqual([
      "Weight gain of more than 2 kg in 48 hours: already handled",
      "Missed milestone: follow-up call: changed elsewhere",
    ]);
    expect(fake.batchCalls).toEqual([
      [
        { id: alertId(2), etag: '"1"' },
        { id: alertId(3), etag: '"1"' },
        { id: alertId(5), etag: '"1"' },
        { id: alertId(6), etag: '"1"' },
      ],
    ]);
    // The selection is cleared, and the queue shows each alert as it is now.
    expect(
      screen.queryByRole("region", { name: "Selected alerts" }),
    ).not.toBeInTheDocument();
    await waitFor(() => {
      expect(rowStatus(alertId(2))).toContain("Acknowledged");
    });
    expect(rowStatus(alertId(5))).toContain("Acknowledged");
    expect(rowStatus(alertId(6))).toContain("Open");
  });

  it("selects every alert with the header checkbox", async () => {
    serve();
    const { user } = await renderQueue();

    await user.click(
      screen.getByRole("checkbox", { name: "Select all alerts on screen" }),
    );
    expect(
      screen.getByRole("region", { name: "Selected alerts" }),
    ).toHaveTextContent("6 alerts selected");

    await user.click(screen.getByRole("button", { name: "Clear selection" }));
    expect(
      screen.getByRole("checkbox", { name: "Select all alerts on screen" }),
    ).not.toBeChecked();
  });

  it("resolves an alert with a note, checked first", async () => {
    const fake = serve();
    const { user } = await renderQueue();

    await user.click(
      within(row(alertId(4))).getByRole("button", { name: /^Resolve:/ }),
    );
    const dialog = await screen.findByRole("dialog", { name: "Resolve alert" });
    expect(dialog).toHaveAccessibleDescription("High heart rate");
    const note = within(dialog).getByLabelText("Resolution note");

    await user.type(note, "   ");
    await user.click(
      within(dialog).getByRole("button", { name: "Resolve alert" }),
    );
    expect(note).toHaveAccessibleDescription(
      /Enter what was done about the alert\./,
    );
    expect(note).toHaveFocus();
    expect(fake.resolveCalls).toHaveLength(0);

    await user.clear(note);
    await user.click(note);
    await user.paste("x".repeat(1001));
    expect(
      await within(dialog).findByText("A note is at most 1000 characters."),
    ).toBeVisible();

    await user.clear(note);
    await user.type(note, "  Called the patient; reading repeated at 72 bpm. ");
    await user.click(
      within(dialog).getByRole("button", { name: "Resolve alert" }),
    );

    await waitFor(() => {
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    });
    expect(fake.resolveCalls).toEqual([
      {
        id: alertId(4),
        ifMatch: '"1"',
        note: "Called the patient; reading repeated at 72 bpm.",
      },
    ]);
    // Resolved alerts leave the default view.
    await waitFor(() => {
      expect(
        document.querySelector(`tr[data-alert-id="${alertId(4)}"]`),
      ).toBeNull();
    });
  });

  it("refreshes and says so when the alert changed elsewhere (412)", async () => {
    const fake = serve();
    const { user } = await renderQueue();
    fake.changeElsewhere(alertId(3), { description: "Updated elsewhere." });

    await user.click(
      within(row(alertId(3))).getByRole("button", { name: /^Acknowledge:/ }),
    );

    expect(await screen.findByText("The alert changed")).toBeVisible();
    expect(
      screen.getByText(/Someone changed "High systolic blood pressure"/),
    ).toBeVisible();
    expect(
      await within(row(alertId(3))).findByText("Updated elsewhere."),
    ).toBeVisible();
    expect(fake.get(alertId(3))?.status).toBe("open");

    // Trying again sends the version the queue now shows.
    await user.click(
      within(row(alertId(3))).getByRole("button", { name: /^Acknowledge:/ }),
    );
    await waitFor(() => {
      expect(fake.get(alertId(3))?.status).toBe("acknowledged");
    });
    expect(fake.acknowledgeCalls.at(-1)?.ifMatch).toBe('"2"');
  });

  it("refreshes and says so when the alert was already handled (409)", async () => {
    const fake = serve();
    const { user } = await renderQueue();
    // Resolved elsewhere with the same version the queue holds, so only the status refuses the action.
    const alert = fake.get(alertId(3));
    if (alert !== undefined) {
      alert.status = "resolved";
    }

    await user.click(
      within(row(alertId(3))).getByRole("button", { name: /^Acknowledge:/ }),
    );

    expect(
      await screen.findByText("The alert was already handled"),
    ).toBeVisible();
    expect(
      screen.getByText(
        /"High systolic blood pressure" was not acknowledged: Alert .* is resolved/,
      ),
    ).toBeVisible();
    await waitFor(() => {
      expect(
        document.querySelector(`tr[data-alert-id="${alertId(3)}"]`),
      ).toBeNull();
    });
    await user.click(screen.getByRole("button", { name: "Dismiss" }));
    expect(
      screen.queryByText("The alert was already handled"),
    ).not.toBeInTheDocument();
  });
});

describe("the queue's keyboard shortcuts", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(fixtureNow));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("moves a roving focus through the rows", async () => {
    serve();
    const { user } = await renderQueue();

    // One row is in the Tab order at a time.
    expect(
      document.querySelectorAll('tr[data-alert-id][tabindex="0"]'),
    ).toHaveLength(1);
    await user.keyboard("j");
    expect(row(alertId(1))).toHaveFocus();
    await user.keyboard("j{ArrowDown}");
    expect(row(alertId(3))).toHaveFocus();
    await user.keyboard("k");
    expect(row(alertId(2))).toHaveFocus();
    await user.keyboard("{End}");
    expect(row(alertId(6))).toHaveFocus();
    await user.keyboard("{ArrowUp}");
    expect(row(alertId(5))).toHaveFocus();
    await user.keyboard("{Home}");
    expect(row(alertId(1))).toHaveFocus();
    expect(row(alertId(1))).toHaveAttribute("tabindex", "0");
    expect(row(alertId(5))).toHaveAttribute("tabindex", "-1");
  });

  it("opens the focused alert's case with Enter", async () => {
    serve();
    const { user, router } = await renderQueue();

    await user.keyboard("j{Enter}");

    await waitFor(() => {
      expect(router.state.location.pathname).toBe(`/cases/${fixtureCaseId}`);
    });
  });

  it("selects with x and Space, acknowledges the selection with Shift+A, and clears it with Escape", async () => {
    const fake = serve();
    const { user } = await renderQueue();

    await user.keyboard("jx j  {Escape}");
    expect(
      screen.queryByRole("region", { name: "Selected alerts" }),
    ).not.toBeInTheDocument();

    await user.keyboard("{Home}xj ");
    expect(
      screen.getByRole("region", { name: "Selected alerts" }),
    ).toHaveTextContent("2 alerts selected");
    await user.keyboard("{Shift>}A{/Shift}");

    expect(await screen.findByText("2 acknowledged")).toBeVisible();
    expect(fake.batchCalls).toHaveLength(1);
  });

  it("acknowledges with a and resolves with r", async () => {
    const fake = serve();
    const { user } = await renderQueue();

    await user.keyboard("jjja");
    await waitFor(() => {
      expect(fake.get(alertId(3))?.status).toBe("acknowledged");
    });

    await user.keyboard("r");
    const dialog = await screen.findByRole("dialog", { name: "Resolve alert" });
    expect(within(dialog).getByLabelText("Resolution note")).toHaveFocus();
    await user.keyboard("Reviewed with the clinician.");
    await user.click(
      within(dialog).getByRole("button", { name: "Resolve alert" }),
    );
    await waitFor(() => {
      expect(fake.get(alertId(3))?.status).toBe("resolved");
    });
  });

  it("does not act while typing, in a dialog, or with a modifier", async () => {
    const fake = serve();
    const { user } = await renderQueue();

    await user.keyboard("jr");
    const dialog = await screen.findByRole("dialog", { name: "Resolve alert" });
    // Typing the shortcut letters writes them into the note.
    await user.keyboard("jkxa?");
    expect(within(dialog).getByLabelText("Resolution note")).toHaveValue(
      "jkxa?",
    );
    expect(
      screen.queryByRole("dialog", { name: "Keyboard shortcuts" }),
    ).not.toBeInTheDocument();
    await user.keyboard("{Escape}");
    await waitFor(() => {
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    });
    // The focus is back on the row the dialog was opened from.
    expect(row(alertId(1))).toHaveFocus();

    await user.keyboard("{Control>}a{/Control}{Meta>}x{/Meta}");
    expect(fake.acknowledgeCalls).toHaveLength(0);
    expect(
      screen.queryByRole("region", { name: "Selected alerts" }),
    ).not.toBeInTheDocument();
  });

  it("lists the shortcuts with ?", async () => {
    serve();
    const { user } = await renderQueue();

    await user.keyboard("?");

    const dialog = await screen.findByRole("dialog", {
      name: "Keyboard shortcuts",
    });
    expect(
      within(dialog).getByText("Acknowledge the selected alerts"),
    ).toBeVisible();
    expect(within(dialog).getByText("Next alert")).toBeVisible();
    expect(await axe(dialog)).toHaveNoViolations();
  });

  it("turns the single-key shortcuts off and on again, keeping the arrow keys (WCAG 2.1.4)", async () => {
    const fake = serve();
    const { user } = await renderQueue();

    await user.click(
      screen.getByRole("button", { name: "Keyboard shortcuts" }),
    );
    const dialog = await screen.findByRole("dialog", {
      name: "Keyboard shortcuts",
    });
    const option = within(dialog).getByRole("checkbox", {
      name: "Single-key shortcuts",
    });
    expect(option).toBeChecked();
    await user.click(option);
    expect(option).not.toBeChecked();
    expect(characterShortcutsEnabled()).toBe(false);
    await user.keyboard("{Escape}");
    await waitFor(() => {
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    });

    // Letters and ? do nothing now; the arrow keys still move through the rows.
    await user.keyboard("j?");
    expect(document.querySelector("tr[data-alert-id]:focus")).toBeNull();
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    row(alertId(1)).focus();
    await user.keyboard("a{ArrowDown}");
    expect(row(alertId(2))).toHaveFocus();
    expect(fake.acknowledgeCalls).toHaveLength(0);

    setCharacterShortcutsEnabled(true);
    await user.keyboard("j");
    expect(row(alertId(3))).toHaveFocus();
  });

  it("lists and runs no triage shortcut for a read-only role", async () => {
    const fake = serve();
    const { user } = await renderQueue(demoPersonas.omar);

    await user.keyboard("jxa{Shift>}A{/Shift}");
    expect(fake.acknowledgeCalls).toHaveLength(0);
    expect(fake.batchCalls).toHaveLength(0);

    await user.keyboard("?");
    const dialog = await screen.findByRole("dialog", {
      name: "Keyboard shortcuts",
    });
    expect(within(dialog).getByText("Next alert")).toBeVisible();
    expect(
      within(dialog).queryByText("Acknowledge the alert"),
    ).not.toBeInTheDocument();
  });

  it("triages ten alerts with the keyboard only", async () => {
    const fake = serve(new AlertApiFake(manyAlerts(10)));
    const { user } = await renderQueue();
    const ids = manyAlerts(10)
      .sort((a, b) => {
        const rank = { critical: 0, high: 1, medium: 2, low: 3 };
        return (
          rank[a.severity] - rank[b.severity] ||
          Date.parse(a.raisedAt) - Date.parse(b.raisedAt)
        );
      })
      .map((alert) => alert.id);

    // Four acknowledged one by one: a, then j to the next.
    await user.keyboard("j");
    for (const id of ids.slice(0, 4)) {
      expect(row(id)).toHaveFocus();
      await user.keyboard("a");
      await waitFor(() => {
        expect(fake.get(id)?.status).toBe("acknowledged");
      });
      await user.keyboard("j");
    }
    // Four selected with x and acknowledged together with Shift+A.
    for (const id of ids.slice(4, 8)) {
      expect(row(id)).toHaveFocus();
      await user.keyboard("xj");
    }
    await user.keyboard("{Shift>}A{/Shift}");
    expect(await screen.findByText("4 acknowledged")).toBeVisible();
    // Two resolved with a note: r, type, then Tab to the button and Enter.
    for (const id of ids.slice(8, 10)) {
      await user.keyboard("{End}");
      if (id === ids[8]) {
        await user.keyboard("k");
      }
      expect(row(id)).toHaveFocus();
      await user.keyboard("r");
      await screen.findByRole("dialog", { name: "Resolve alert" });
      await user.keyboard("Handled by phone.");
      await user.tab();
      await user.tab();
      expect(
        screen.getByRole("button", { name: "Resolve alert" }),
      ).toHaveFocus();
      await user.keyboard("{Enter}");
      await waitFor(() => {
        expect(fake.get(id)?.status).toBe("resolved");
      });
      await waitFor(() => {
        expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
      });
    }

    expect(fake.alerts.map((alert) => alert.status).sort()).toEqual([
      ...Array<string>(8).fill("acknowledged"),
      ...Array<string>(2).fill("resolved"),
    ]);
  });
});
