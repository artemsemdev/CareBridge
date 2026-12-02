import { useQueryClient } from "@tanstack/react-query";
import type { QueryClient } from "@tanstack/react-query";
import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { AppProviders } from "@/app/providers/AppProviders";
import { defaultStaleTime } from "@/shared/api";
import { createTestQueryClient } from "@/test";

let seen: QueryClient | undefined;

/** A test-only component that records the query client it gets from the context. */
function QueryClientProbe() {
  const queryClient = useQueryClient();
  // eslint-disable-next-line react-hooks/globals -- the test reads what the component saw.
  seen = queryClient;
  return <p>ready</p>;
}

describe("AppProviders", () => {
  it("provides a query client with the CareBridge defaults", () => {
    render(
      <AppProviders>
        <QueryClientProbe />
      </AppProviders>,
    );

    expect(screen.getByText("ready")).toBeVisible();
    expect(seen?.getDefaultOptions().queries?.staleTime).toBe(defaultStaleTime);
  });

  it("uses the query client it is given", () => {
    const queryClient = createTestQueryClient();

    render(
      <AppProviders queryClient={queryClient}>
        <QueryClientProbe />
      </AppProviders>,
    );

    expect(seen).toBe(queryClient);
  });
});
