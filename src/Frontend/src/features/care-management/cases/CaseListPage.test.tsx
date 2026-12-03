import { fireEvent, screen, waitFor, within } from "@testing-library/react";
import { http } from "msw";
import { describe, expect, it } from "vitest";
import {
  buildCaseList,
  sampleCaseload,
} from "@/features/care-management/testing/case-fixtures";
import { caseListHandler } from "@/features/care-management/testing/handlers";
import { problemResponse } from "@/shared/api/testing/bff";
import { demoPersonas } from "@/shared/auth/demo-personas";
import type { CurrentUser } from "@/shared/auth/types";
import { axe, server } from "@/test";
import { renderRoute } from "@/test/router";

// The case list at /cases, through the app's router and the MSW handlers of the Care Management API
// (src/features/care-management/testing/handlers.ts): the search params are the filters, and the filters are the
// request's query.

/** Records the query string of every list request the page sends. */
function recordListRequests(cases = sampleCaseload) {
  const requests: URLSearchParams[] = [];
  server.use(
    caseListHandler(cases, (url) => {
      requests.push(url.searchParams);
    }),
  );
  return requests;
}

async function renderCases(
  path: string,
  user: CurrentUser = demoPersonas.cora,
) {
  const result = renderRoute(path, { user });
  await screen.findByRole("heading", { level: 1, name: "Cases" });
  return result;
}

function statusFilter(name: string) {
  return within(
    screen.getByRole("group", { name: "Filter by status" }),
  ).getByRole("button", { name });
}

async function findTable() {
  return screen.findByRole("table", { name: "Cases, newest discharge first" });
}

function rowsOf(table: HTMLElement) {
  // The first row is the header row.
  return within(table).getAllByRole("row").slice(1);
}

describe("CaseListPage", () => {
  it("shows the caseload as an accessible table, each case linked", async () => {
    const { container } = await renderCases("/cases");

    const table = await findTable();
    const headers = within(table).getAllByRole("columnheader");
    expect(headers.map((header) => header.textContent)).toEqual([
      "Patient",
      "Diagnosis",
      "Discharged",
      "Opened",
      "Status",
    ]);
    expect(headers[2]).toHaveAttribute("aria-sort", "descending");
    // Only the sorted column has aria-sort (the WAI-ARIA sortable table pattern).
    expect(
      headers.filter((header) => header.hasAttribute("aria-sort")),
    ).toHaveLength(1);
    expect(rowsOf(table)).toHaveLength(sampleCaseload.length);

    const first = sampleCaseload[0];
    const link = within(table).getByRole("link", { name: first?.patientRef });
    expect(link).toHaveAttribute("href", `/cases/${first?.id ?? ""}`);
    expect(within(table).getByText("On hold")).toBeVisible();
    const firstRow = within(link.closest("tr") as HTMLElement);
    expect(firstRow.getByText("28 Nov 2026")).toBeVisible();
    expect(firstRow.getByText("29 Nov 2026")).toHaveAttribute(
      "datetime",
      "2026-11-29T09:15:00+00:00",
    );
    expect(screen.getByRole("status", { name: "" })).toHaveTextContent(
      `Showing all ${String(sampleCaseload.length)} cases.`,
    );
    expect(await axe(container)).toHaveNoViolations();
  });

  it("is usable with the keyboard: the filters, the sortable headers, then each case's link", async () => {
    const { user } = await renderCases("/cases");
    await findTable();

    const firstLink = screen.getByRole("link", {
      name: sampleCaseload[0]?.patientRef,
    });
    // Tab from the last filter through the sort buttons to the first case.
    screen.getByLabelText("Discharged to").focus();
    for (const header of ["Discharged", "Opened", "Status"]) {
      await user.tab();
      expect(screen.getByRole("button", { name: header })).toHaveFocus();
    }
    await user.tab();
    expect(firstLink).toHaveFocus();
    await user.tab();
    expect(
      screen.getByRole("link", { name: sampleCaseload[1]?.patientRef }),
    ).toHaveFocus();
  });

  it("shows a skeleton while the first page loads", async () => {
    let release: (() => void) | undefined;
    const released = new Promise<void>((resolve) => {
      release = resolve;
    });
    server.use(
      // Holds the request, then lets the default handler answer it.
      http.get("/api/care-management/v1/cases", async () => {
        await released;
        return undefined;
      }),
    );
    await renderCases("/cases");

    expect(await screen.findByText("Loading cases…")).toBeInTheDocument();
    expect(screen.queryByRole("table")).not.toBeInTheDocument();

    release?.();
    expect(await findTable()).toBeVisible();
    expect(screen.queryByText("Loading cases…")).not.toBeInTheDocument();
  });

  it("says when there are no cases yet", async () => {
    server.use(caseListHandler([]));
    await renderCases("/cases");

    expect(
      await screen.findByRole("heading", { name: "No cases yet" }),
    ).toBeVisible();
    expect(
      screen.getByText("Open the first case with New case."),
    ).toBeVisible();
  });

  it("says when the filters match nothing, and clears them", async () => {
    const { router, user } = await renderCases("/cases?patientRef=PT-1");

    expect(
      await screen.findByRole("heading", {
        name: "No cases match these filters",
      }),
    ).toBeVisible();
    const empty = screen
      .getByRole("heading", { name: "No cases match these filters" })
      .closest("[data-slot=empty]");
    await user.click(
      within(empty as HTMLElement).getByRole("button", {
        name: "Clear filters",
      }),
    );

    expect(await findTable()).toBeVisible();
    expect(router.state.location.href).toBe("/cases");
  });

  it("shows a failed request as problem details and tries again", async () => {
    server.use(
      http.get("/api/care-management/v1/cases", () =>
        problemResponse(503, { title: "Service Unavailable" }),
      ),
    );
    const { container, user } = await renderCases("/cases");

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent("Something went wrong");
    expect(alert).toHaveTextContent("HTTP 503");
    expect(alert).toHaveTextContent("4bf92f3577b34da6a3ce929d0e0e4736");
    expect(await axe(container)).toHaveNoViolations();

    server.use(caseListHandler());
    await user.click(within(alert).getByRole("button", { name: "Try again" }));

    expect(await findTable()).toBeVisible();
  });

  it("shows the API's field errors for filters it refuses", async () => {
    server.use(
      http.get("/api/care-management/v1/cases", () =>
        problemResponse(400, {
          title: "One or more validation errors occurred.",
          errors: {
            dischargedTo: ["dischargedTo must not be before dischargedFrom."],
          },
        }),
      ),
    );
    await renderCases(
      "/cases?dischargedFrom=2026-11-20&dischargedTo=2026-11-01",
    );

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent(
      "dischargedTo: dischargedTo must not be before dischargedFrom.",
    );
  });
});

describe("CaseListPage filters", () => {
  it("puts the statuses in the address and sends them to the API", async () => {
    const requests = recordListRequests();
    const { router, user } = await renderCases("/cases");
    await findTable();
    expect(statusFilter("All statuses")).toHaveAttribute(
      "aria-pressed",
      "true",
    );

    await user.click(statusFilter("On hold"));

    expect(statusFilter("On hold")).toHaveAttribute("aria-pressed", "true");
    expect(statusFilter("All statuses")).toHaveAttribute(
      "aria-pressed",
      "false",
    );
    expect(router.state.location.href).toBe("/cases?status=onHold");
    await waitFor(() => {
      expect(rowsOf(screen.getByRole("table"))).toHaveLength(1);
    });
    expect(requests.at(-1)?.getAll("status")).toEqual(["onHold"]);

    await user.click(statusFilter("Active"));

    // Several statuses: one param in the address, repeated params for the API, both in the filter's order.
    expect(router.state.location.search).toEqual({ status: "active,onHold" });
    await waitFor(() => {
      expect(rowsOf(screen.getByRole("table"))).toHaveLength(3);
    });
    expect(requests.at(-1)?.getAll("status")).toEqual(["active", "onHold"]);

    await user.click(statusFilter("All statuses"));
    expect(router.state.location.href).toBe("/cases");
  });

  it("puts the discharge date range in the address and sends it to the API", async () => {
    const requests = recordListRequests();
    const { router } = await renderCases("/cases");
    await findTable();

    fireEvent.change(screen.getByLabelText("Discharged from"), {
      target: { value: "2026-11-24" },
    });
    fireEvent.change(screen.getByLabelText("Discharged to"), {
      target: { value: "2026-11-26" },
    });

    await waitFor(() => {
      expect(router.state.location.search).toEqual({
        dischargedFrom: "2026-11-24",
        dischargedTo: "2026-11-26",
      });
    });
    await waitFor(() => {
      expect(rowsOf(screen.getByRole("table"))).toHaveLength(3);
    });
    const last = requests.at(-1);
    expect(last?.get("dischargedFrom")).toBe("2026-11-24");
    expect(last?.get("dischargedTo")).toBe("2026-11-26");
    // Each date limits the other's picker.
    expect(screen.getByLabelText("Discharged from")).toHaveAttribute(
      "max",
      "2026-11-26",
    );
    expect(screen.getByLabelText("Discharged to")).toHaveAttribute(
      "min",
      "2026-11-24",
    );

    fireEvent.change(screen.getByLabelText("Discharged from"), {
      target: { value: "" },
    });
    await waitFor(() => {
      expect(router.state.location.search).toEqual({
        dischargedTo: "2026-11-26",
      });
    });
  });

  it("searches by patient reference once typing pauses", async () => {
    const requests = recordListRequests();
    const { router, user } = await renderCases("/cases");
    await findTable();
    const requestsBefore = requests.length;

    await user.type(screen.getByLabelText("Patient reference"), "pt-900002");

    // One request for the whole word, not one per keystroke.
    await waitFor(() => {
      expect(router.state.location.search).toEqual({ patientRef: "PT-900002" });
    });
    await waitFor(() => {
      expect(rowsOf(screen.getByRole("table"))).toHaveLength(1);
    });
    expect(requests.slice(requestsBefore)).toHaveLength(1);
    expect(requests.at(-1)?.get("patientRef")).toBe("PT-900002");
    // The search box keeps what was typed.
    expect(screen.getByLabelText("Patient reference")).toHaveValue("pt-900002");
  });

  it("explains a search the API would refuse, and does not send it", async () => {
    const requests = recordListRequests();
    const { router, user } = await renderCases("/cases");
    await findTable();
    const requestsBefore = requests.length;
    const search = screen.getByLabelText("Patient reference");

    // The start of "PT-" is not wrong yet.
    await user.type(search, "PT");
    expect(search).not.toHaveAttribute("aria-invalid");

    await user.clear(search);
    await user.type(search, "Jane");

    expect(search).toHaveAttribute("aria-invalid", "true");
    expect(search).toHaveAccessibleDescription(
      "Search by the start of a reference: PT- and up to 10 digits.",
    );
    await new Promise((resolve) => setTimeout(resolve, 400));
    expect(router.state.location.href).toBe("/cases");
    expect(requests.slice(requestsBefore)).toHaveLength(0);
  });

  it("restores every filter from the address, as after a reload", async () => {
    const requests = recordListRequests();
    const address =
      "/cases?status=active%2ConHold&dischargedFrom=2026-11-01&dischargedTo=2026-11-30&patientRef=PT-9000";

    const { router, container } = await renderCases(address);
    await findTable();

    expect(router.state.location.href).toBe(address);
    expect(statusFilter("Active")).toHaveAttribute("aria-pressed", "true");
    expect(statusFilter("On hold")).toHaveAttribute("aria-pressed", "true");
    expect(statusFilter("Closed")).toHaveAttribute("aria-pressed", "false");
    expect(screen.getByLabelText("Discharged from")).toHaveValue("2026-11-01");
    expect(screen.getByLabelText("Discharged to")).toHaveValue("2026-11-30");
    expect(screen.getByLabelText("Patient reference")).toHaveValue("PT-9000");
    const sent = requests.at(-1);
    expect(sent?.getAll("status")).toEqual(["active", "onHold"]);
    expect(sent?.get("dischargedFrom")).toBe("2026-11-01");
    expect(sent?.get("dischargedTo")).toBe("2026-11-30");
    expect(sent?.get("patientRef")).toBe("PT-9000");
    expect(screen.getByRole("button", { name: "Clear filters" })).toBeVisible();
    expect(await axe(container)).toHaveNoViolations();
  });

  it("corrects an address with invalid filters", async () => {
    const { router } = await renderCases(
      "/cases?status=archived&dischargedFrom=yesterday&patientRef=Jane",
    );
    await findTable();

    expect(statusFilter("All statuses")).toHaveAttribute(
      "aria-pressed",
      "true",
    );
    expect(router.state.location.href).toBe("/cases");
  });

  it("follows the back button, search box included", async () => {
    const { router, user } = await renderCases("/cases");
    await findTable();
    await user.type(screen.getByLabelText("Patient reference"), "PT-9");
    await waitFor(() => {
      expect(router.state.location.search).toEqual({ patientRef: "PT-9" });
    });
    await user.click(statusFilter("Closed"));
    expect(router.state.location.search).toEqual({
      status: "closed",
      patientRef: "PT-9",
    });

    await user.click(screen.getByRole("button", { name: "Clear filters" }));
    await waitFor(() => {
      expect(screen.getByLabelText("Patient reference")).toHaveValue("");
    });

    router.history.back();
    await waitFor(() => {
      expect(screen.getByLabelText("Patient reference")).toHaveValue("PT-9");
    });
    expect(statusFilter("Closed")).toHaveAttribute("aria-pressed", "true");
  });
});

describe("CaseListPage sorting", () => {
  function sortButton(name: string) {
    return screen.getByRole("button", { name });
  }

  function columnHeader(name: string) {
    return screen.getByRole("columnheader", { name });
  }

  function patientRefs() {
    return rowsOf(screen.getByRole("table")).map(
      (row) => within(row).getByRole("link").textContent,
    );
  }

  it("sorts by a column header: the address, the request, the rows and aria-sort", async () => {
    const requests = recordListRequests();
    const { router, user } = await renderCases("/cases");
    await findTable();
    expect(requests.at(-1)?.has("sort")).toBe(false);

    await user.click(sortButton("Status"));

    // The status sorts in lifecycle order first: open, active, on hold, readmitted, closed.
    expect(router.state.location.href).toBe("/cases?sort=status");
    expect(
      await screen.findByRole("table", { name: "Cases by status, open first" }),
    ).toBeVisible();
    await waitFor(() => {
      expect(patientRefs()).toEqual([
        "PT-900006",
        "PT-900001",
        "PT-900003",
        "PT-900002",
        "PT-900004",
        "PT-900005",
      ]);
    });
    expect(requests.at(-1)?.get("sort")).toBe("status");
    expect(columnHeader("Status")).toHaveAttribute("aria-sort", "ascending");
    expect(columnHeader("Discharged")).not.toHaveAttribute("aria-sort");

    // The same header again reverses the order.
    await user.click(sortButton("Status"));

    expect(router.state.location.href).toBe("/cases?sort=-status");
    await waitFor(() => {
      expect(patientRefs()[0]).toBe("PT-900005");
    });
    expect(requests.at(-1)?.get("sort")).toBe("-status");
    expect(columnHeader("Status")).toHaveAttribute("aria-sort", "descending");

    // A date column starts with the newest; the default order leaves the address and the request without a sort.
    await user.click(sortButton("Discharged"));

    // (The default list was the first request, so it comes from the cache.)
    expect(router.state.location.href).toBe("/cases");
    await findTable();
    await waitFor(() => {
      expect(patientRefs()[0]).toBe("PT-900001");
    });
    expect(requests.map((request) => request.get("sort"))).toEqual([
      null,
      "status",
      "-status",
    ]);
    expect(columnHeader("Discharged")).toHaveAttribute(
      "aria-sort",
      "descending",
    );
    expect(columnHeader("Status")).not.toHaveAttribute("aria-sort");
  });

  it("sorts with the keyboard", async () => {
    const requests = recordListRequests();
    const { router, user } = await renderCases("/cases");
    await findTable();

    sortButton("Opened").focus();
    await user.keyboard("{Enter}");

    expect(router.state.location.href).toBe("/cases?sort=-openedAt");
    await waitFor(() => {
      expect(requests.at(-1)?.get("sort")).toBe("-openedAt");
    });
    expect(columnHeader("Opened")).toHaveAttribute("aria-sort", "descending");
    expect(sortButton("Opened")).toHaveFocus();

    await user.keyboard(" ");

    expect(router.state.location.href).toBe("/cases?sort=openedAt");
    expect(columnHeader("Opened")).toHaveAttribute("aria-sort", "ascending");
  });

  it("restores the sort with the filters from the address, as after a reload", async () => {
    const requests = recordListRequests();
    const address = "/cases?status=active%2ConHold&sort=openedAt";

    const { router, container } = await renderCases(address);

    expect(
      await screen.findByRole("table", {
        name: "Cases, earliest opened first",
      }),
    ).toBeVisible();
    expect(router.state.location.href).toBe(address);
    expect(columnHeader("Opened")).toHaveAttribute("aria-sort", "ascending");
    const sent = requests.at(-1);
    expect(sent?.get("sort")).toBe("openedAt");
    expect(sent?.getAll("status")).toEqual(["active", "onHold"]);
    expect(patientRefs()).toEqual(["PT-900003", "PT-900002", "PT-900001"]);
    expect(await axe(container)).toHaveNoViolations();
  });

  it.each([
    ["the default sort", "/cases?sort=-dischargeDate"],
    ["an unknown sort", "/cases?sort=name"],
    ["a sort in another case", "/cases?sort=Status"],
  ])("leaves %s out of the address and the request", async (_case, path) => {
    const requests = recordListRequests();
    const { router } = await renderCases(path);
    await findTable();

    expect(router.state.location.href).toBe("/cases");
    expect(requests.at(-1)?.has("sort")).toBe(false);
    expect(columnHeader("Discharged")).toHaveAttribute(
      "aria-sort",
      "descending",
    );
  });

  it("keeps the sort when the filters are cleared", async () => {
    const { router, user } = await renderCases(
      "/cases?status=closed&sort=-openedAt",
    );
    await screen.findByRole("table");

    await user.click(screen.getByRole("button", { name: "Clear filters" }));

    expect(router.state.location.href).toBe("/cases?sort=-openedAt");
  });

  it("loads the next page in the same order", async () => {
    const requests = recordListRequests(buildCaseList(30));
    const { user } = await renderCases("/cases?sort=status");
    const table = await screen.findByRole("table", {
      name: "Cases by status, open first",
    });
    expect(rowsOf(table)).toHaveLength(25);

    await user.click(screen.getByRole("button", { name: "Load more" }));

    await waitFor(() => {
      expect(rowsOf(table)).toHaveLength(30);
    });
    expect(requests.at(-1)?.get("cursor")).toBe("25");
    expect(requests.at(-1)?.get("sort")).toBe("status");
  });
});

describe("CaseListPage pagination", () => {
  it("loads the next page with the API's cursor and appends it", async () => {
    const requests = recordListRequests(buildCaseList(30));
    const { user, container } = await renderCases("/cases?status=active");

    const table = await findTable();
    expect(rowsOf(table)).toHaveLength(25);
    expect(screen.getByText("Showing the first 25 cases.")).toBeVisible();
    expect(requests.at(-1)?.get("cursor")).toBeNull();
    expect(requests.at(-1)?.get("pageSize")).toBe("25");

    await user.click(screen.getByRole("button", { name: "Load more" }));

    await waitFor(() => {
      expect(rowsOf(table)).toHaveLength(30);
    });
    expect(screen.getByText("Showing all 30 cases.")).toBeVisible();
    expect(requests.at(-1)?.get("cursor")).toBe("25");
    // The next page keeps the filters.
    expect(requests.at(-1)?.getAll("status")).toEqual(["active"]);
    expect(
      screen.queryByRole("button", { name: "Load more" }),
    ).not.toBeInTheDocument();
    expect(await axe(container)).toHaveNoViolations();
  });

  it("keeps the loaded rows when the next page fails", async () => {
    const cases = buildCaseList(30);
    server.use(
      http.get("/api/care-management/v1/cases", ({ request }) => {
        if (new URL(request.url).searchParams.has("cursor")) {
          return problemResponse(500, { title: "Internal Server Error" });
        }
        return undefined;
      }),
      caseListHandler(cases),
    );
    const { user } = await renderCases("/cases");
    const table = await findTable();

    await user.click(screen.getByRole("button", { name: "Load more" }));

    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Something went wrong",
    );
    expect(rowsOf(table)).toHaveLength(25);
  });
});

describe("CaseListPage role gating", () => {
  it("offers New case to a care coordinator (cases.write)", async () => {
    await renderCases("/cases", demoPersonas.cora);

    expect(screen.getByRole("button", { name: "New case" })).toBeVisible();
  });

  it.each([
    ["a clinician", demoPersonas.drLee],
    ["an operations manager", demoPersonas.omar],
  ])(
    "does not offer New case to %s, who may only read cases",
    async (_role, persona) => {
      server.use(caseListHandler([]));
      await renderCases("/cases", persona);
      await screen.findByRole("heading", { name: "No cases yet" });

      expect(
        screen.queryByRole("button", { name: "New case" }),
      ).not.toBeInTheDocument();
      expect(
        screen.getByText(
          "Cases appear here once a care coordinator opens them.",
        ),
      ).toBeVisible();
    },
  );
});
