import { RouterProvider } from "@tanstack/react-router";
import { useState } from "react";
import { AppProviders } from "@/app/providers/AppProviders";
import { createAppRouter } from "@/app/router";
import type { AppRouter } from "@/app/router";
import { ThemeProvider } from "@/shared/theme/ThemeProvider";

interface AppProps {
  /**
   * Default: a router on the browser's history, created once per mounted app with its query client. Tests pass one
   * on a memory history (`renderRoute` in src/test/router.tsx).
   */
  router?: AppRouter;
}

/**
 * Root component: the router (#54) inside the app-wide providers. The router renders the app shell (the root route,
 * src/routes/__root.tsx) and the page of the current route; the signed-in user comes from the BFF (`/bff/user`).
 */
export function App({ router: givenRouter }: AppProps) {
  const [router] = useState(() => givenRouter ?? createAppRouter());
  return (
    <AppProviders queryClient={router.options.context.queryClient}>
      <ThemeProvider>
        <RouterProvider router={router} />
      </ThemeProvider>
    </AppProviders>
  );
}
