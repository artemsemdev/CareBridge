import type { Decorator } from "@storybook/react-vite";
import {
  createMemoryHistory,
  createRootRoute,
  createRouter,
  RouterProvider,
} from "@tanstack/react-router";
import { useState } from "react";
import type { ReactNode } from "react";
import { waitFor } from "storybook/test";

interface StoryRouterProps {
  path: string;
  children: ReactNode;
}

/** A one-route router on a memory history at `path`, which renders the story whatever the path. */
function StoryRouter({ path, children }: StoryRouterProps) {
  const [router] = useState(() => {
    const render = () => children;
    return createRouter({
      routeTree: createRootRoute({
        component: render,
        notFoundComponent: render,
      }),
      history: createMemoryHistory({ initialEntries: [path] }),
    });
  });
  return <RouterProvider router={router} />;
}

/**
 * Waits until a story decorated with `withRouter` has rendered: the router renders its route after its first load,
 * which may come after the play function starts. Call it first in such a play function.
 */
export async function waitForStory(canvasElement: HTMLElement): Promise<void> {
  await waitFor(() => {
    if (canvasElement.textContent === "") {
      throw new Error("The story's route has not rendered yet.");
    }
  });
}

/**
 * For stories of components that use the router (`Link`, `useLocation`): renders the story inside a router at
 * `path`, so links get their `href` and location hooks their value. The app's routes are not loaded; a story that
 * needs them belongs in a router test (src/test/router.tsx) instead.
 */
export function withRouter(path = "/"): Decorator {
  return function RouterDecorator(Story) {
    return (
      <StoryRouter path={path}>
        <Story />
      </StoryRouter>
    );
  };
}
