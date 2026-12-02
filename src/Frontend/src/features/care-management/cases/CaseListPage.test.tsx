import { screen, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { demoPersonas } from "@/shared/auth/demo-personas";
import { axe } from "@/test";
import { renderRoute } from "@/test/router";

// The case list skeleton at /cases, through the app's router: the search params are its state.

async function renderCases(path: string) {
  const result = renderRoute(path, { user: demoPersonas.cora });
  await screen.findByRole("heading", { level: 1, name: "Cases" });
  return result;
}

function statusFilter(name: string) {
  return within(
    screen.getByRole("group", { name: "Filter by status" }),
  ).getByRole("button", { name });
}

describe("CaseListPage", () => {
  it("restores the filter and the page from the address", async () => {
    const { container } = await renderCases("/cases?status=completed&page=4");

    expect(statusFilter("Completed")).toHaveAttribute("aria-pressed", "true");
    expect(statusFilter("All")).toHaveAttribute("aria-pressed", "false");
    expect(screen.getByText("Page 4")).toBeVisible();
    expect(screen.getByText(/Showing completed cases, page 4\./)).toBeVisible();
    expect(await axe(container)).toHaveNoViolations();
  });

  it("shows all statuses on page 1 for an address with invalid values", async () => {
    const { router } = await renderCases("/cases?status=archived&page=-3");

    expect(statusFilter("All")).toHaveAttribute("aria-pressed", "true");
    expect(screen.getByText("Page 1")).toBeVisible();
    // The router writes the corrected address back: the invalid values are gone, and page 1 is the default.
    expect(router.state.location.href).toBe("/cases");
  });

  it("puts a new filter in the address and starts again at page 1", async () => {
    const { router, user } = await renderCases("/cases?page=5");

    await user.click(statusFilter("Monitoring"));

    expect(statusFilter("Monitoring")).toHaveAttribute("aria-pressed", "true");
    expect(screen.getByText("Page 1")).toBeVisible();
    // The default page is left out of the address.
    expect(router.state.location.href).toBe("/cases?status=monitoring");

    await user.click(statusFilter("All"));
    expect(router.state.location.href).toBe("/cases");
  });

  it("pages forward and back through the address, keeping the filter", async () => {
    const { router, user } = await renderCases("/cases?status=active");
    const pagination = screen.getByRole("navigation", { name: "Pagination" });

    expect(
      within(pagination).getByRole("button", { name: "Previous" }),
    ).toBeDisabled();

    await user.click(within(pagination).getByRole("link", { name: "Next" }));
    expect(await screen.findByText("Page 2")).toBeVisible();
    expect(router.state.location.href).toBe("/cases?status=active&page=2");

    await user.click(
      within(pagination).getByRole("link", { name: "Previous" }),
    );
    expect(await screen.findByText("Page 1")).toBeVisible();
    expect(router.state.location.href).toBe("/cases?status=active");

    // The browser's back button returns to the previous list.
    router.history.back();
    expect(await screen.findByText("Page 2")).toBeVisible();
  });

  it("offers no next page after the last one", async () => {
    await renderCases("/cases?page=10000");

    const pagination = screen.getByRole("navigation", { name: "Pagination" });
    expect(
      within(pagination).getByRole("button", { name: "Next" }),
    ).toBeDisabled();
    expect(
      within(pagination).getByRole("link", { name: "Previous" }),
    ).toHaveAttribute("href", "/cases?page=9999");
  });
});
