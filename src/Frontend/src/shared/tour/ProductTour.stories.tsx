import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, screen, waitFor, within } from "storybook/test";
import { tourStepsFor } from "@/app/demo/tour-steps";
import { demoPersonas } from "@/shared/auth/demo-personas";
import type { CurrentUser } from "@/shared/auth/types";
import { profilesFor } from "@/shared/demo/persona-profiles";
import { SyntheticDataBanner } from "@/shared/demo/SyntheticDataBanner";
import { AppShell } from "@/shared/layout/AppShell";
import { ProductTour } from "@/shared/tour/ProductTour";

interface TourInShellProps {
  user: CurrentUser;
  onClose: () => void;
}

/** The tour as the app shows it: over the shell of a demo, with the synthetic-data banner and the persona switcher. */
function TourInShell({ user, onClose }: TourInShellProps) {
  return (
    <AppShell
      user={user}
      currentPath="/"
      counts={{ inbox: 3, alerts: 4, tasks: 12 }}
      onNavigate={fn()}
      onSignOut={fn()}
      onStartTour={fn()}
      notice={<SyntheticDataBanner lastResetAt="2026-12-05T06:00:00Z" />}
      switchPersonas={profilesFor(["dr-lee", "omar", "ava"])}
      onSwitchPersona={fn()}
    >
      <div className="flex max-w-3xl flex-col gap-2">
        <h1 className="text-3xl font-semibold tracking-tight">
          Welcome, {user.name}
        </h1>
        <p className="text-muted-foreground">Synthetic page content.</p>
      </div>
      <ProductTour steps={tourStepsFor(user)} onClose={onClose} />
    </AppShell>
  );
}

const meta = {
  title: "Demo/Product tour",
  component: TourInShell,
  parameters: { layout: "fullscreen" },
  args: { user: demoPersonas.cora, onClose: fn() },
} satisfies Meta<typeof TourInShell>;

export default meta;
type Story = StoryObj<typeof meta>;

/**
 * Cora's tour, on its second step: the step next to the Cases link, which is outlined (on a small screen, where the
 * sidebar is closed, the step shows in the middle). The focus is on Next; the arrow keys move between the steps.
 */
export const CoraSecondStep: Story = {
  tags: ["visual"],
  play: async ({ canvas, userEvent }) => {
    const welcome = await screen.findByRole("dialog", {
      name: "Welcome, Cora",
    });
    await waitFor(() =>
      expect(
        within(welcome).getByRole("button", { name: "Next" }),
      ).toHaveFocus(),
    );
    await userEvent.click(
      within(welcome).getByRole("button", { name: "Next" }),
    );
    const step = await screen.findByRole("dialog", {
      name: "Cases: your caseload",
    });
    await expect(step).toHaveTextContent("Product tour · Step 2 of 7");
    // The step's element is outlined while the sidebar shows it (wide screens).
    const cases = canvas.getByRole("link", { name: "Cases" });
    if (cases.getClientRects().length > 0) {
      await expect(cases).toHaveAttribute("data-tour-active");
    }
  },
};

/** The keyboard: the arrow keys move between the steps; Escape ends the tour. */
export const Keyboard: Story = {
  args: { user: demoPersonas.ava },
  play: async ({ userEvent, args }) => {
    await screen.findByRole("dialog", { name: "Welcome, Ava" });
    await userEvent.keyboard("{ArrowRight}");
    // Each step is positioned next to its element once it shows: wait for it.
    await waitFor(() =>
      expect(
        screen.getByRole("dialog", { name: "The audit log" }),
      ).toBeVisible(),
    );
    await userEvent.keyboard("{ArrowLeft}");
    await waitFor(() =>
      expect(
        screen.getByRole("dialog", { name: "Welcome, Ava" }),
      ).toBeVisible(),
    );
    await userEvent.keyboard("{Escape}");
    await expect(args.onClose).toHaveBeenCalledOnce();
  },
};

/** The last step points at the user menu, which replays the tour and switches persona; Finish ends the tour. */
export const LastStep: Story = {
  args: { user: demoPersonas.drLee },
  play: async ({ userEvent, args }) => {
    await screen.findByRole("dialog", { name: "Welcome, Dr. Lee" });
    for (let step = 1; step < 6; step += 1) {
      await userEvent.keyboard("{ArrowRight}");
    }
    const last = await screen.findByRole("dialog", {
      name: "Switch persona, or replay this tour",
    });
    await expect(last).toHaveTextContent("Step 6 of 6");
    await userEvent.click(within(last).getByRole("button", { name: "Finish" }));
    await expect(args.onClose).toHaveBeenCalledOnce();
  },
};
