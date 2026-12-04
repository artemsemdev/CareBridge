import { screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fileSaver } from "@/features/audit/api/file-saver";
import {
  auditCaseId,
  auditFixtureNow,
  brokenChain,
  buildAuditRecords,
  coraUserId,
  otherAuditCaseId,
  sampleAuditRecords,
} from "@/features/audit/testing/audit-fixtures";
import {
  AuditApiFake,
  auditCsvHeader,
} from "@/features/audit/testing/audit-handlers";
import type { AuditRecordResponse } from "@/shared/api/generated/audit";
import { demoPersonas } from "@/shared/auth/demo-personas";
import type { CurrentUser } from "@/shared/auth/types";
import { axe, server } from "@/test";
import { renderRoute } from "@/test/router";

// The audit explorer (/audit, #88) through the app's router, against a fake of the audit API
// (testing/audit-handlers.ts): who sees what, the filters in the address, the pages, a record's detail, the chain's
// status and the export of a case's trail.

function serve(records: AuditRecordResponse[] = sampleAuditRecords) {
  const fake = new AuditApiFake(structuredClone(records));
  server.use(...fake.handlers());
  return fake;
}

async function renderExplorer(
  path = "/audit",
  user: CurrentUser = demoPersonas.ava,
) {
  const result = renderRoute(path, { user });
  // The first render of a file loads the route's code, which takes longer with coverage on.
  await screen.findByRole(
    "heading",
    { level: 1, name: "Audit log" },
    { timeout: 5_000 },
  );
  return result;
}

function rows() {
  return [...document.querySelectorAll("tr[data-audit-record]")];
}

async function loaded(count: number) {
  await waitFor(() => {
    expect(rows()).toHaveLength(count);
  });
}

function chainCard() {
  return screen.getByRole("region", { name: "Hash chain" });
}

describe("the audit explorer", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(auditFixtureNow));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("shows the auditor the records newest first and the chain verified, with when it was checked", async () => {
    const fake = serve();
    const { container } = await renderExplorer();
    await loaded(5);

    const [first] = rows();
    expect(first).toHaveTextContent("case-opened");
    expect(first).toHaveTextContent("#5");
    expect(
      within(first as HTMLElement).getByRole("link", {
        name: "case-opened, record 5",
      }),
    ).toHaveAttribute("href", expect.stringContaining("record=") as string);

    const card = chainCard();
    expect(await within(card).findByText("Chain verified")).toBeVisible();
    expect(card).toHaveTextContent("Checked 4 Dec 2026, 09:30:00 UTC");
    expect(card).toHaveTextContent(
      "All 5 records link to the one before and match their hashes, up to record #5.",
    );
    expect(fake.requestsTo("verify")).toHaveLength(1);
    expect(
      screen.getByText(/To export a case's audit trail as CSV/),
    ).toBeVisible();
    expect(await axe(container)).toHaveNoViolations();
  });

  it("gives the operations manager the log without the chain's verification or the export", async () => {
    const fake = serve();
    await renderExplorer(`/audit?caseId=${auditCaseId}`, demoPersonas.omar);
    await loaded(4);

    expect(
      screen.queryByRole("region", { name: "Hash chain" }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: /Export/ }),
    ).not.toBeInTheDocument();
    expect(fake.requestsTo("verify")).toHaveLength(0);
  });

  it.each([
    ["Cora", demoPersonas.cora],
    ["Dr. Lee", demoPersonas.drLee],
  ])("shows %s the 403 page", async (_, user) => {
    const fake = serve();
    renderRoute("/audit", { user });

    expect(
      await screen.findByRole(
        "heading",
        { level: 1, name: "You do not have access to this page" },
        { timeout: 5_000 },
      ),
    ).toBeVisible();
    expect(
      within(screen.getByRole("navigation", { name: "Main" })).queryByRole(
        "link",
        { name: "Audit log" },
      ),
    ).not.toBeInTheDocument();
    expect(fake.requests).toHaveLength(0);
  });

  it("filters by case, actor, event type and days, in the address and the request", async () => {
    const fake = serve();
    const { router, user } = await renderExplorer();
    await loaded(5);
    const form = screen.getByRole("search", { name: "Filter the audit log" });

    await user.type(within(form).getByLabelText("Case ID"), auditCaseId);
    await user.type(within(form).getByLabelText("Actor (user ID)"), coraUserId);
    await user.selectOptions(
      within(form).getByLabelText("Event type"),
      "carebridge.care-management.case-opened",
    );
    await user.type(
      within(form).getByLabelText("Occurred from (UTC)"),
      "2026-12-01",
    );
    await user.type(
      within(form).getByLabelText("Occurred to (UTC)"),
      "2026-12-02",
    );
    await user.click(
      within(form).getByRole("button", { name: "Apply filters" }),
    );

    await loaded(1);
    expect(router.state.location.search).toEqual({
      caseId: auditCaseId,
      actorId: coraUserId,
      eventType: "carebridge.care-management.case-opened",
      from: "2026-12-01",
      to: "2026-12-02",
    });
    const query = fake.requestsTo("list").at(-1)?.searchParams;
    expect(query?.get("caseId")).toBe(auditCaseId);
    expect(query?.get("actorId")).toBe(coraUserId);
    expect(query?.get("from")).toBe("2026-12-01T00:00:00Z");
    expect(query?.get("to")).toBe("2026-12-02T23:59:59.999999Z");

    await user.click(screen.getByRole("button", { name: "Clear filters" }));

    await loaded(5);
    expect(router.state.location.search).toEqual({});
  });

  it("reports an id that is not a UUID on its field and changes nothing", async () => {
    serve();
    const { router, user } = await renderExplorer();
    await loaded(5);

    const caseField = screen.getByLabelText("Case ID");
    await user.type(caseField, "PT-900001");
    await user.click(screen.getByRole("button", { name: "Apply filters" }));

    expect(caseField).toHaveAttribute("aria-invalid", "true");
    expect(caseField).toHaveAccessibleDescription(
      "Enter a whole ID: 32 hexadecimal digits in five groups.",
    );
    expect(router.state.location.search).toEqual({});
  });

  it("says when no record matches, and clears the filters from there", async () => {
    serve();
    const { router, user } = await renderExplorer(
      "/audit?eventType=carebridge.coordination.appointment-missed",
    );

    expect(
      await screen.findByRole("heading", {
        level: 3,
        name: "No records match these filters",
      }),
    ).toBeVisible();
    const empty = screen
      .getByRole("heading", { name: "No records match these filters" })
      .closest("[data-slot=empty]");
    await user.click(
      within(empty as HTMLElement).getByRole("button", {
        name: "Clear filters",
      }),
    );

    await loaded(5);
    expect(router.state.location.search).toEqual({});
  });

  it("loads the next page with Load more", async () => {
    const fake = serve(buildAuditRecords(30));
    const { user } = await renderExplorer();
    await loaded(25);
    expect(
      screen.getByText(/Showing 25 records, newest first; there are more/),
    ).toBeVisible();

    await user.click(screen.getByRole("button", { name: "Load more" }));

    await loaded(30);
    expect(fake.requestsTo("list").at(-1)?.searchParams.get("cursor")).toBe(
      "25",
    );
  });

  it("shows a failed list with Try again", async () => {
    const fake = serve();
    fake.failures.list = 503;
    const { user } = await renderExplorer("/audit", demoPersonas.omar);

    const problem = await screen.findByRole("alert");
    expect(problem).toHaveTextContent("HTTP 503");
    fake.failures.list = undefined;
    await user.click(
      within(problem).getByRole("button", { name: "Try again" }),
    );

    await loaded(5);
  });

  it("opens a record with its payload and hashes, and from it the case's records", async () => {
    serve();
    const { router, user } = await renderExplorer();
    await loaded(5);

    await user.click(
      screen.getByRole("link", { name: "alert-raised, record 2" }),
    );

    const sheet = await screen.findByRole("dialog", {
      name: "Audit record #2",
    });
    expect(router.state.location.search).toEqual({
      record: sampleAuditRecords[1]?.id,
    });
    expect(sheet).toHaveTextContent("carebridge.monitoring.alert-raised");
    expect(
      within(sheet).getByRole("region", { name: "Payload" }),
    ).toHaveTextContent('"ruleCode": "threshold.systolic-blood-pressure"');
    const chain = within(sheet).getByRole("region", { name: "Hash chain" });
    expect(chain).toHaveTextContent(sampleAuditRecords[1]?.hash ?? "");
    expect(chain).toHaveTextContent(sampleAuditRecords[1]?.previousHash ?? "");

    await user.click(
      within(sheet).getByRole("button", { name: "Show this case's records" }),
    );

    await loaded(4);
    expect(router.state.location.search).toEqual({ caseId: auditCaseId });
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("says when a linked record does not exist", async () => {
    serve();
    // The open sheet hides the page from the accessibility tree: wait for the sheet, not the page's heading.
    renderRoute("/audit?record=019ae0d4-a0d1-7000-8000-000000000099", {
      user: demoPersonas.ava,
    });

    const sheet = await screen.findByRole(
      "dialog",
      { name: "Audit record" },
      { timeout: 5_000 },
    );
    expect(await within(sheet).findByRole("alert")).toHaveTextContent(
      "Record not found (HTTP 404)",
    );
  });

  it("shows a broken chain's first broken link and why, and verifies again on request", async () => {
    const fake = serve();
    fake.verification = brokenChain;
    const { user } = await renderExplorer();

    const card = chainCard();
    expect(await within(card).findByText("Chain broken")).toBeVisible();
    expect(within(card).getByRole("alert")).toHaveTextContent(
      "First broken link: record #3. The record's stored fields no longer match its hash: it was changed.",
    );
    expect(card).toHaveTextContent("The 2 records before it verified.");

    await user.click(
      within(card).getByRole("button", { name: "Verify again" }),
    );

    await waitFor(() => {
      expect(fake.requestsTo("verify")).toHaveLength(2);
    });
  });

  it("shows a failed verification as a problem", async () => {
    const fake = serve();
    fake.failures.verify = 500;
    await renderExplorer();

    expect(await within(chainCard()).findByRole("alert")).toHaveTextContent(
      "HTTP 500",
    );
  });

  it("exports a case's audit trail through the API client and saves it as a CSV file", async () => {
    const fake = serve();
    const save = vi
      .spyOn(fileSaver, "save")
      .mockImplementation(() => undefined);
    const { user } = await renderExplorer(`/audit?caseId=${auditCaseId}`);
    await loaded(4);

    await user.click(
      screen.getByRole("button", {
        name: "Export the case's audit trail (CSV)",
      }),
    );

    await waitFor(() => {
      expect(save).toHaveBeenCalledOnce();
    });
    const [blob, fileName] = save.mock.calls[0] ?? [new Blob(), ""];
    expect(fileName).toBe(`audit-trail-${auditCaseId}.csv`);
    const lines = (await blob.text()).trimEnd().split("\r\n");
    expect(lines[0]).toBe(auditCsvHeader);
    expect(lines.slice(1).map((line) => line.split(",")[0])).toEqual([
      "1",
      "2",
      "3",
      "4",
    ]);
    expect(lines.join("\n")).not.toContain(otherAuditCaseId);
    // The fake answers 401 without X-CSRF, as the BFF does: the export went through the API client.
    expect(fake.requestsTo("export")).toHaveLength(1);
    expect(await screen.findByText("Audit trail exported")).toBeVisible();
    expect(
      screen.getByText(`audit-trail-${auditCaseId}.csv: 4 records.`),
    ).toBeVisible();
  });

  it("says when the export fails", async () => {
    const fake = serve();
    fake.failures.export = 503;
    const save = vi
      .spyOn(fileSaver, "save")
      .mockImplementation(() => undefined);
    const { user } = await renderExplorer(`/audit?caseId=${auditCaseId}`);
    await loaded(4);

    await user.click(
      screen.getByRole("button", {
        name: "Export the case's audit trail (CSV)",
      }),
    );

    expect(await screen.findByText(/^Export failed/)).toBeVisible();
    expect(save).not.toHaveBeenCalled();
  });
});
