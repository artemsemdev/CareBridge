import { useMutation, useQueryClient } from "@tanstack/react-query";
import { act, renderHook, waitFor } from "@testing-library/react";
import { describe, expect, expectTypeOf, it } from "vitest";
import {
  caseKeys,
  caseListQueryOptions,
  caseQueryOptions,
  openCaseMutationOptions,
} from "@/features/care-management/api/cases";
import {
  caseSorts,
  caseStatuses,
} from "@/features/care-management/cases/case-list-search";
import {
  buildCaseList,
  buildCaseResponse,
} from "@/features/care-management/testing/case-fixtures";
import {
  caseDetailHandler,
  caseListHandler,
  openCaseHandler,
} from "@/features/care-management/testing/handlers";
import type { OpenCaseCall } from "@/features/care-management/testing/handlers";
import { ApiError } from "@/shared/api";
import type {
  CaseStatus,
  operations,
} from "@/shared/api/generated/care-management";
import { problemResponse } from "@/shared/api/testing/bff";
import { createQueryWrapper, createTestQueryClient, server } from "@/test";

describe("the generated API types the feature relies on", () => {
  it("lists every case status in the filter", () => {
    expectTypeOf<(typeof caseStatuses)[number]>().toEqualTypeOf<CaseStatus>();
  });

  it("lists every order the API sorts by", () => {
    type ApiSort = NonNullable<
      NonNullable<operations["ListCases"]["parameters"]["query"]>["sort"]
    >;
    expectTypeOf<(typeof caseSorts)[number]>().toEqualTypeOf<ApiSort>();
  });
});

describe("caseListQueryOptions", () => {
  it("pages through the list with the API's cursor", async () => {
    const urls: URL[] = [];
    server.use(
      caseListHandler(buildCaseList(30), (url) => {
        urls.push(url);
      }),
    );
    const queryClient = createTestQueryClient();
    const options = caseListQueryOptions({ status: ["active"] });

    const list = await queryClient.infiniteQuery({ ...options, pages: 3 });

    // Two pages: the second says there is no more, so there is no third request.
    expect(list.pages.map((page) => page.items.length)).toEqual([25, 5]);
    expect(list.pageParams).toEqual([undefined, "25"]);
    expect(urls.map((url) => url.searchParams.get("cursor"))).toEqual([
      null,
      "25",
    ]);
    expect(
      urls.every((url) => url.searchParams.get("status") === "active"),
    ).toBe(true);
    expect(
      queryClient.getQueryData(caseKeys.list({ status: ["active"] })),
    ).toBe(list);
  });
});

describe("caseListQueryOptions sort", () => {
  it("sends the sort with every page, and keys the list by it", async () => {
    const urls: URL[] = [];
    server.use(
      caseListHandler(buildCaseList(30), (url) => {
        urls.push(url);
      }),
    );
    const queryClient = createTestQueryClient();

    const list = await queryClient.infiniteQuery({
      ...caseListQueryOptions({ sort: "-status" }),
      pages: 2,
    });

    expect(list.pages.map((page) => page.items.length)).toEqual([25, 5]);
    expect(urls.map((url) => url.searchParams.get("sort"))).toEqual([
      "-status",
      "-status",
    ]);
    expect(caseKeys.list({ sort: "-status" })).not.toEqual(caseKeys.list({}));
  });
});

describe("caseQueryOptions", () => {
  it("loads one case with its ETag", async () => {
    const opened = buildCaseResponse();
    server.use(caseDetailHandler([opened]));

    await expect(
      createTestQueryClient().query(caseQueryOptions(opened.id)),
    ).resolves.toEqual({ data: opened, etag: '"1"' });
  });

  it("throws the API's problem for a missing case", async () => {
    server.use(caseDetailHandler([]));

    await expect(
      createTestQueryClient().query(caseQueryOptions("missing")),
    ).rejects.toBeInstanceOf(ApiError);
  });
});

describe("openCaseMutationOptions", () => {
  it("sends the Idempotency-Key, seeds the case and marks the lists stale without refetching them", async () => {
    const calls: OpenCaseCall[] = [];
    server.use(
      openCaseHandler(calls),
      // A list refetch would fail the test: the mutation must not wait for one.
      caseListHandler([]),
    );
    const queryClient = createTestQueryClient();
    queryClient.setQueryData(caseKeys.list({}), {
      pages: [],
      pageParams: [],
    });
    const { result } = renderHook(
      () => useMutation(openCaseMutationOptions(useQueryClient())),
      { wrapper: createQueryWrapper(queryClient) },
    );

    let openedId = "";
    await act(async () => {
      const opened = await result.current.mutateAsync({
        request: {
          patientRef: "PT-000123",
          primaryDiagnosis: "I50.9",
          dischargeDate: "2026-11-28",
        },
        idempotencyKey: "key-1",
      });
      openedId = opened.data.id;
    });

    expect(calls[0]?.idempotencyKey).toBe("key-1");
    expect(queryClient.getQueryData(caseKeys.detail(openedId))).toMatchObject({
      data: {
        patientRef: "PT-000123",
        carePlan: { templateCode: "heart-failure", status: "active" },
      },
      etag: '"1"',
    });
    expect(queryClient.getQueryState(caseKeys.list({}))?.isInvalidated).toBe(
      true,
    );
  });

  it("fails with the API's validation errors", async () => {
    server.use(
      openCaseHandler([], () =>
        problemResponse(400, {
          errors: { patientRef: ["A patient reference is required."] },
        }),
      ),
    );
    const { result } = renderHook(
      () => useMutation(openCaseMutationOptions(useQueryClient())),
      { wrapper: createQueryWrapper() },
    );

    act(() => {
      result.current.mutate({
        request: {
          patientRef: "",
          primaryDiagnosis: "I50.9",
          dischargeDate: "2026-11-28",
        },
        idempotencyKey: "key-2",
      });
    });

    await waitFor(() => {
      expect(result.current.isError).toBe(true);
    });
    expect(result.current.error).toMatchObject({
      status: 400,
      errors: { patientRef: ["A patient reference is required."] },
    });
  });
});
