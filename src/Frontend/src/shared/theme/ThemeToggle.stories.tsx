import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, screen, waitFor } from "storybook/test";
import { ThemeToggle } from "@/shared/theme/ThemeToggle";

const meta = {
  title: "Theme/Theme toggle",
  component: ThemeToggle,
} satisfies Meta<typeof ThemeToggle>;

export default meta;
type Story = StoryObj<typeof meta>;

/** Light, dark or the system setting; the choice switches the tokens at once. */
export const SwitchTheme: Story = {
  play: async ({ canvas, userEvent }) => {
    const html = document.documentElement;
    const startedDark = html.classList.contains("dark");

    await userEvent.click(canvas.getByRole("button", { name: "Color theme" }));
    await userEvent.click(
      await screen.findByRole("menuitemradio", {
        name: startedDark ? "Light" : "Dark",
      }),
    );
    await waitFor(() =>
      expect(html.classList.contains("dark")).toBe(!startedDark),
    );
    await waitFor(() =>
      expect(screen.queryByRole("menu")).not.toBeInTheDocument(),
    );
  },
};
