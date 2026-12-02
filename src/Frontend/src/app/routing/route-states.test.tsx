import { render, screen, within } from "@testing-library/react";
import { userEvent } from "@testing-library/user-event";
import {
  createMemoryHistory,
  createRootRoute,
  createRoute,
  createRouter,
  RouterProvider,
} from "@tanstack/react-router";
import { http } from "msw";
import { describe, expect, it, vi } from "vitest";
import { RouteErrorComponent } from "@/app/routing/RouteErrorComponent";
import { RoutePendingComponent } from "@/app/routing/RoutePendingComponent";
import { ApiError } from "@/shared/api";
import { problemResponse } from "@/shared/api/testing/bff";
import { demoPersonas } from "@/shared/auth/demo-personas";
import { sessionHandler } from "@/shared/auth/testing/bff-session";
import { stubLayoutApis } from "@/shared/testing/browser-apis";
import { axe, server } from "@/test";
import { renderRoute } from "@/test/router";

// The route-level states: 404, the error component and the root error page, and the pending component.

describe("not found", () => {
  it("shows the 404 page inside the shell, with a way home", async () => {
    const { router, user, container } = renderRoute("/no/such/page?x=1", {
      user: demoPersonas.cora,
    });

    expect(
      await screen.findByRole("heading", { level: 1, name: "Page not found" }),
    ).toBeVisible();
    expect(
      within(screen.getByRole("main")).getByText("/no/such/page"),
    ).toBeVisible();
    expect(screen.getByRole("navigation", { name: "Main" })).toBeVisible();
    expect(await axe(container)).toHaveNoViolations();

    await user.click(screen.getByRole("link", { name: "Go to Home" }));

    expect(
      await screen.findByRole("heading", { level: 1, name: "Welcome, Cora" }),
    ).toBeVisible();
    expect(router.state.location.pathname).toBe("/");
  });

  it("shows the 404 page to an anonymous visitor too, without a sign-in", async () => {
    renderRoute("/missing");

    expect(
      await screen.findByRole("heading", { level: 1, name: "Page not found" }),
    ).toBeVisible();
    expect(screen.getByRole("button", { name: "Sign in" })).toBeVisible();
  });
});

describe("the session cannot be read", () => {
  it("shows the problem on its own page and tries again", async () => {
    vi.spyOn(console, "error").mockImplementation(() => undefined);
    server.use(
      http.get("/bff/user", () =>
        problemResponse(503, {
          title: "Service Unavailable",
          traceId: "0af7651916cd43dd8448eb211c80319c",
        }),
      ),
    );
    const { user, container } = renderRoute("/cases");

    expect(
      await screen.findByRole("heading", {
        level: 1,
        name: "CareBridge could not start",
      }),
    ).toBeVisible();
    const alert = screen.getByRole("alert");
    expect(alert).toHaveTextContent("HTTP 503");
    expect(alert).toHaveTextContent("0af7651916cd43dd8448eb211c80319c");
    expect(await axe(container)).toHaveNoViolations();

    server.use(sessionHandler(demoPersonas.cora));
    await user.click(screen.getByRole("button", { name: "Try again" }));

    expect(
      await screen.findByRole("heading", { level: 1, name: "Cases" }),
    ).toBeVisible();
  });

  it("does not take a response that is not a user for a signed-in one", async () => {
    vi.spyOn(console, "error").mockImplementation(() => undefined);
    server.use(
      http.get("/bff/user", () => Response.json({ name: "No subject" })),
    );
    renderRoute("/");

    expect(
      await screen.findByRole("heading", {
        level: 1,
        name: "CareBridge could not start",
      }),
    ).toBeVisible();
    expect(
      screen.queryByRole("navigation", { name: "Main" }),
    ).not.toBeInTheDocument();
  });
});

describe("RouteErrorComponent", () => {
  /** A one-route app whose page fails until `healthy` is set, rendered with the app's route error component. */
  function renderFailingRoute() {
    stubLayoutApis();
    const state = { healthy: false };
    const rootRoute = createRootRoute();
    const pageRoute = createRoute({
      getParentRoute: () => rootRoute,
      path: "/",
      errorComponent: RouteErrorComponent,
      component: function CasePage() {
        if (!state.healthy) {
          throw new ApiError({
            status: 502,
            title: "Bad Gateway",
            traceId: "4bf92f3577b34da6a3ce929d0e0e4736",
          });
        }
        return <h1>3 open cases</h1>;
      },
    });
    const router = createRouter({
      routeTree: rootRoute.addChildren([pageRoute]),
      history: createMemoryHistory({ initialEntries: ["/"] }),
    });
    const user = userEvent.setup();
    render(<RouterProvider router={router} />);
    return { state, user };
  }

  it("shows a failed page as problem details, and renders it again on Try again", async () => {
    vi.spyOn(console, "error").mockImplementation(() => undefined);
    const { state, user } = renderFailingRoute();

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent("Something went wrong (HTTP 502)");
    expect(alert).toHaveTextContent("4bf92f3577b34da6a3ce929d0e0e4736");

    state.healthy = true;
    await user.click(screen.getByRole("button", { name: "Try again" }));

    expect(
      await screen.findByRole("heading", { name: "3 open cases" }),
    ).toBeVisible();
  });
});

describe("RoutePendingComponent", () => {
  it("announces that the page is loading", () => {
    render(<RoutePendingComponent />);

    expect(screen.getByRole("status")).toHaveTextContent("Loading the page…");
  });
});
