// EXAMPLE ONLY. The breaking-change guard of #53, as a type test: it pins the shapes the sample's code relies on,
// so `pnpm typecheck` (tsconfig.test.json) fails when a regenerated OpenAPI document renames, removes or retypes one
// of these members. A real feature pins the shapes its screens rely on the same way, or simply uses them: any typed
// use of a removed member fails the type check too (README.md, "A breaking API change fails the type check").
import { describe, expectTypeOf, it } from "vitest";
import type {
  GetExampleItemResponse,
  OpenExampleItemRequest,
  OpenExampleItemResponse,
  paths,
} from "@/shared/api/generated/sample-context";

describe("the sample context's generated types", () => {
  it("pin the item returned by GET /v1/example-items/{id}", () => {
    expectTypeOf<GetExampleItemResponse>().toEqualTypeOf<{
      id: string;
      title: string;
      status: string;
      openedAt: string;
      closedAt: null | string;
    }>();
  });

  it("pin the request and response of POST /v1/example-items", () => {
    expectTypeOf<OpenExampleItemRequest>().toEqualTypeOf<{
      title: null | string;
    }>();
    expectTypeOf<OpenExampleItemResponse>().toEqualTypeOf<{
      id: string;
      title: string;
      status: string;
      openedAt: string;
    }>();
  });

  it("pin the routes and their path parameters", () => {
    expectTypeOf<keyof paths>().toEqualTypeOf<
      "/v1/example-items" | "/v1/example-items/{id}"
    >();
    expectTypeOf<
      paths["/v1/example-items/{id}"]["get"]["parameters"]["path"]
    >().toEqualTypeOf<{ id: string }>();
  });
});
