// EXAMPLE ONLY: how a feature tests its queries and mutations against the MSW handlers generated from its OpenAPI
// document (src/test/msw/handlers.ts registers them), overriding one handler per test where it needs another answer.
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { renderHook, waitFor } from "@testing-library/react";
import { http } from "msw";
import { describe, expect, it } from "vitest";
import { ApiError, toFormErrors } from "@/shared/api";
import {
  exampleItemKeys,
  exampleItemQueryOptions,
  openExampleItemMutationOptions,
} from "@/shared/api/examples/sample-context/example-items";
import { sampleContextExamples } from "@/shared/api/generated/testing/sample-context.handlers";
import { problemResponse } from "@/shared/api/testing/bff";
import { createQueryWrapper, createTestQueryClient, server } from "@/test";

const itemId = sampleContextExamples.GetExampleItem.id;

describe("exampleItemQueryOptions", () => {
  it("loads an item from the generated handler", async () => {
    const { result } = renderHook(
      () => useQuery(exampleItemQueryOptions(itemId)),
      { wrapper: createQueryWrapper() },
    );

    await waitFor(() => {
      expect(result.current.isSuccess).toBe(true);
    });
    expect(result.current.data).toEqual(sampleContextExamples.GetExampleItem);
  });

  it("caches the item under its detail key", async () => {
    const queryClient = createTestQueryClient();

    const item = await queryClient.query(exampleItemQueryOptions(itemId));

    // The key from queryOptions types getQueryData: no cast, no hand-written type.
    expect(
      queryClient.getQueryData(exampleItemQueryOptions(itemId).queryKey),
    ).toBe(item);
    expect(queryClient.getQueryData(exampleItemKeys.detail(itemId))).toBe(item);
  });

  it("surfaces a problem response as a typed ApiError", async () => {
    server.use(
      http.get("/api/sample-context/v1/example-items/:id", () =>
        problemResponse(404, {
          title: "Not Found",
          detail: `Example item ${itemId} does not exist.`,
        }),
      ),
    );

    const { result } = renderHook(
      () => useQuery(exampleItemQueryOptions(itemId)),
      { wrapper: createQueryWrapper() },
    );

    await waitFor(() => {
      expect(result.current.isError).toBe(true);
    });
    expect(result.current.error).toBeInstanceOf(ApiError);
    expect(result.current.error).toMatchObject({
      status: 404,
      detail: `Example item ${itemId} does not exist.`,
    });
  });
});

describe("openExampleItemMutationOptions", () => {
  function renderOpenExampleItem() {
    const queryClient = createTestQueryClient();
    const view = renderHook(
      () => useMutation(openExampleItemMutationOptions(useQueryClient())),
      { wrapper: createQueryWrapper(queryClient) },
    );
    return { queryClient, ...view };
  }

  it("sends the request and its Idempotency-Key, and returns the created item", async () => {
    let sent: { body: unknown; key: string | null } | undefined;
    server.use(
      http.post("/api/sample-context/v1/example-items", async ({ request }) => {
        sent = {
          body: await request.clone().json(),
          key: request.headers.get("Idempotency-Key"),
        };
        return undefined; // Falls through to the generated handler.
      }),
    );
    const { result } = renderOpenExampleItem();
    // One key per submit, generated when the user submits (features/README.md).
    const idempotencyKey = crypto.randomUUID();

    const created = await result.current.mutateAsync({
      request: { title: "Call the patient" },
      idempotencyKey,
    });

    expect(created).toEqual(sampleContextExamples.OpenExampleItem);
    expect(sent).toEqual({
      body: { title: "Call the patient" },
      key: idempotencyKey,
    });
  });

  it("invalidates every list of the resource, and no detail", async () => {
    const { queryClient, result } = renderOpenExampleItem();
    queryClient.setQueryData(exampleItemKeys.list({ status: "Open" }), []);
    queryClient.setQueryData(
      exampleItemKeys.detail(itemId),
      sampleContextExamples.GetExampleItem,
    );

    await result.current.mutateAsync({
      request: { title: "Call the patient" },
      idempotencyKey: crypto.randomUUID(),
    });

    expect(
      queryClient.getQueryState(exampleItemKeys.list({ status: "Open" }))
        ?.isInvalidated,
    ).toBe(true);
    expect(
      queryClient.getQueryState(exampleItemKeys.detail(itemId))?.isInvalidated,
    ).toBe(false);
  });

  it("maps a validation problem to field errors for the form", async () => {
    server.use(
      http.post("/api/sample-context/v1/example-items", () =>
        problemResponse(400, {
          title: "One or more validation errors occurred.",
          errors: { title: ["The Title field is required."] },
        }),
      ),
    );
    const { result } = renderOpenExampleItem();

    result.current.mutate({
      request: { title: null },
      idempotencyKey: crypto.randomUUID(),
    });

    await waitFor(() => {
      expect(result.current.isError).toBe(true);
    });
    expect(toFormErrors(result.current.error, { fields: ["title"] })).toEqual({
      fieldErrors: { title: "The Title field is required." },
      formErrors: [],
    });
  });
});
