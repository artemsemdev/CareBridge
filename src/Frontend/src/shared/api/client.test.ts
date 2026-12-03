import { http, HttpResponse } from "msw";
import createClient from "openapi-fetch";
import { describe, expect, it } from "vitest";
import {
  ApiError,
  NetworkError,
  UnauthorizedError,
} from "@/shared/api/api-error";
import {
  createApiClient,
  csrfHeader,
  unwrap,
  unwrapVersioned,
} from "@/shared/api/client";
import { sampleContextApi } from "@/shared/api/generated/sample-context";
import { sampleContextExamples } from "@/shared/api/generated/testing/sample-context.handlers";
import { problemResponse } from "@/shared/api/testing/bff";
import { server } from "@/test";

// The client is tested through its generated instance for the sample context and MSW, the way features use it.
const itemUrl = "/api/sample-context/v1/example-items/:id";
const itemId = "6f1c2a7e-9d4b-4c3e-8a5f-1b2c3d4e5f60";

function getItem(id = itemId) {
  return unwrap(
    sampleContextApi.GET("/v1/example-items/{id}", {
      params: { path: { id } },
    }),
  );
}

describe("the API client", () => {
  it("calls the BFF on the page's origin under /api/<context>", async () => {
    let url = "";
    server.use(
      http.get(itemUrl, ({ request }) => {
        url = request.url;
        return HttpResponse.json(sampleContextExamples.GetExampleItem);
      }),
    );

    await getItem();

    expect(url).toBe(
      `${globalThis.location.origin}/api/sample-context/v1/example-items/${itemId}`,
    );
  });

  it("sends X-CSRF: 1 on every request (ADR-018)", async () => {
    const seen: (string | null)[] = [];
    server.use(
      http.all("/api/sample-context/*", ({ request }) => {
        seen.push(request.headers.get("X-CSRF"));
        return HttpResponse.json(sampleContextExamples.OpenExampleItem, {
          status: 201,
        });
      }),
    );

    await sampleContextApi.GET("/v1/example-items/{id}", {
      params: { path: { id: itemId } },
    });
    await sampleContextApi.POST("/v1/example-items", {
      body: { title: "Call the patient" },
    });

    expect(csrfHeader).toEqual({ name: "X-CSRF", value: "1" });
    expect(seen).toEqual(["1", "1"]);
  });

  it("sends the session cookie to its own origin only (credentials: same-origin)", async () => {
    let credentials: RequestCredentials | undefined;
    server.use(
      http.get(itemUrl, ({ request }) => {
        credentials = request.credentials;
        return HttpResponse.json(sampleContextExamples.GetExampleItem);
      }),
    );

    await getItem();

    expect(credentials).toBe("same-origin");
  });

  it("passes the generated handlers' CSRF check, which a bare fetch fails", async () => {
    await expect(getItem()).resolves.toEqual(
      sampleContextExamples.GetExampleItem,
    );

    const bare = await fetch(`/api/sample-context/v1/example-items/${itemId}`);
    expect(bare.status).toBe(401);
  });

  it("throws an ApiError with the problem details of a failed response", async () => {
    server.use(
      http.get(itemUrl, () =>
        problemResponse(404, {
          title: "Not Found",
          detail: `Example item ${itemId} does not exist.`,
        }),
      ),
    );

    const error = await getItem().catch((caught: unknown) => caught);

    expect(error).toBeInstanceOf(ApiError);
    expect(error).toMatchObject({
      status: 404,
      detail: `Example item ${itemId} does not exist.`,
      traceId: "4bf92f3577b34da6a3ce929d0e0e4736",
    });
  });

  it("throws an UnauthorizedError for a 401", async () => {
    server.use(
      http.get(itemUrl, () => new HttpResponse(null, { status: 401 })),
    );

    await expect(getItem()).rejects.toBeInstanceOf(UnauthorizedError);
  });

  it("throws a NetworkError when the request gets no response", async () => {
    server.use(http.get(itemUrl, () => HttpResponse.error()));

    const error = await getItem().catch((caught: unknown) => caught);

    expect(error).toBeInstanceOf(NetworkError);
    expect((error as NetworkError).cause).toBeInstanceOf(TypeError);
  });

  it("keeps the AbortError of a cancelled request", async () => {
    const controller = new AbortController();
    controller.abort();

    const error = await sampleContextApi
      .GET("/v1/example-items/{id}", {
        params: { path: { id: itemId } },
        signal: controller.signal,
      })
      .catch((caught: unknown) => caught);

    expect(error).toBeInstanceOf(Error);
    expect((error as Error).name).toBe("AbortError");
  });

  it("can target another origin, for a BFF that does not serve the page", async () => {
    let url = "";
    server.use(
      http.get(
        "https://bff.example.com/api/sample-context/v1/example-items/:id",
        ({ request }) => {
          url = request.url;
          return HttpResponse.json(sampleContextExamples.GetExampleItem);
        },
      ),
    );
    const client = createApiClient<{
      "/v1/example-items/{id}": {
        get: {
          parameters: { path: { id: string } };
          responses: { 200: { content: { "application/json": object } } };
        };
      };
    }>("sample-context", { origin: "https://bff.example.com" });

    await client.GET("/v1/example-items/{id}", {
      params: { path: { id: "1" } },
    });

    expect(url).toBe(
      "https://bff.example.com/api/sample-context/v1/example-items/1",
    );
  });
});

describe("unwrap", () => {
  it("throws the same ApiError for a client created without the error middleware", async () => {
    server.use(
      http.get(itemUrl, () =>
        problemResponse(409, { title: "Conflict", detail: "Already closed." }),
      ),
    );
    const bare = createClient<{
      "/v1/example-items/{id}": {
        get: {
          parameters: { path: { id: string } };
          responses: {
            200: { content: { "application/json": { id: string } } };
            409: { content: { "application/problem+json": object } };
          };
        };
      };
    }>({ baseUrl: `${globalThis.location.origin}/api/sample-context` });

    const error = await unwrap(
      bare.GET("/v1/example-items/{id}", {
        params: { path: { id: itemId } },
        headers: { "X-CSRF": "1" },
      }),
    ).catch((caught: unknown) => caught);

    expect(error).toBeInstanceOf(ApiError);
    expect(error).toMatchObject({ status: 409, detail: "Already closed." });
  });
});

describe("unwrapVersioned", () => {
  function getVersionedItem() {
    return unwrapVersioned(
      sampleContextApi.GET("/v1/example-items/{id}", {
        params: { path: { id: itemId } },
      }),
    );
  }

  it("returns the body with the ETag the API sent", async () => {
    server.use(
      http.get(itemUrl, () =>
        HttpResponse.json(sampleContextExamples.GetExampleItem, {
          headers: { ETag: '"7"' },
        }),
      ),
    );

    await expect(getVersionedItem()).resolves.toEqual({
      data: sampleContextExamples.GetExampleItem,
      etag: '"7"',
    });
  });

  it("returns a null ETag when the response has none", async () => {
    server.use(
      http.get(itemUrl, () =>
        HttpResponse.json(sampleContextExamples.GetExampleItem),
      ),
    );

    await expect(getVersionedItem()).resolves.toMatchObject({ etag: null });
  });

  it("throws the ApiError of a failed response", async () => {
    server.use(http.get(itemUrl, () => problemResponse(404)));

    await expect(getVersionedItem()).rejects.toMatchObject({ status: 404 });
  });
});
