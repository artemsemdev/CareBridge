import { demoPersonas } from "@/shared/auth/demo-personas";
import type { CurrentUser } from "@/shared/auth/types";

/**
 * DEVELOPMENT FIXTURE, NOT AUTHENTICATION. Until #54 fetches the signed-in user from the BFF (`/bff/user`), the dev
 * server (`pnpm dev`) shows the shell as the synthetic persona Cora, so there is something to look at.
 *
 * `import.meta.env.DEV` is false in `pnpm build`, so production builds get `null` and render the signed-out shell;
 * Vite replaces the condition at build time and the persona data is left out of the bundle. #54 deletes this file.
 */
export const devFixtureUser: CurrentUser | null = import.meta.env.DEV
  ? demoPersonas.cora
  : null;
