import type { ErrorComponentProps } from "@tanstack/react-router";
import { useEffect } from "react";
import { appName } from "@/app/routing/page-title";
import { RouteErrorComponent } from "@/app/routing/RouteErrorComponent";

/**
 * The root route's error component: the session could not be read (`/bff/user` failed, or the BFF is unreachable),
 * so there is no shell to show it in. It renders the problem on its own page, with "Try again", and titles the page
 * after its heading (WCAG 2.4.2).
 */
export function RootErrorComponent(props: ErrorComponentProps) {
  useEffect(() => {
    document.title = `${appName} could not start`;
  }, []);
  return (
    <main className="mx-auto flex min-h-svh w-full max-w-2xl flex-col justify-center gap-4 p-6">
      <h1 className="text-xl font-semibold">CareBridge could not start</h1>
      <RouteErrorComponent {...props} />
    </main>
  );
}
