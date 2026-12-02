// The test utilities, imported by test files only: `import { axe, renderWithProviders, server } from "@/test";`.
export { axe } from "@/test/axe";
export { server } from "@/test/msw/server";
export { createQueryWrapper, createTestQueryClient } from "@/test/query-client";
export { renderWithProviders } from "@/test/render";
// `renderRoute` (src/test/router.tsx) is imported from "@/test/router" directly: it loads the whole app (every route),
// which the other test utilities should not pull into every test file.
export type {
  RenderWithProvidersOptions,
  RenderWithProvidersResult,
} from "@/test/render";
