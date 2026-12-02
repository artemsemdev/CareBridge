import { render } from "@testing-library/react";
import type { RenderOptions, RenderResult } from "@testing-library/react";
import { userEvent } from "@testing-library/user-event";
import type { UserEvent } from "@testing-library/user-event";
import type { ReactElement } from "react";
import { AppProviders } from "@/app/providers/AppProviders";

export type RenderWithProvidersResult = RenderResult & {
  /** A user-event instance set up before rendering, as user-event recommends: `await user.click(button)`. */
  user: UserEvent;
};

/**
 * Renders `ui` inside the app's providers (`AppProviders`), so a component sees the same context it has in the app:
 * the server-state cache (#53) and the router (#54) once they are added there.
 */
export function renderWithProviders(
  ui: ReactElement,
  options: Omit<RenderOptions, "wrapper"> = {},
): RenderWithProvidersResult {
  const user = userEvent.setup();
  return { user, ...render(ui, { ...options, wrapper: AppProviders }) };
}
