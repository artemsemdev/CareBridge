import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, within } from "storybook/test";
import { PersonaLanding } from "@/shared/demo/PersonaLanding";
import { demoPersonaProfiles } from "@/shared/demo/persona-profiles";
import { Alert, AlertDescription, AlertTitle } from "@/shared/ui/alert";

const meta = {
  title: "Demo/Persona landing",
  component: PersonaLanding,
  parameters: { layout: "padded" },
  decorators: [
    (Story) => (
      <main>
        <Story />
      </main>
    ),
  ],
  args: {
    personas: demoPersonaProfiles,
    onSignIn: fn(),
    onSignInWithPassword: fn(),
  },
} satisfies Meta<typeof PersonaLanding>;

export default meta;
type Story = StoryObj<typeof meta>;

/** The four personas, each with its role, what it does, what to try and its one-click sign-in. */
export const AllPersonas: Story = {
  tags: ["visual"],
  play: async ({ canvas, userEvent, args }) => {
    const personas = canvas.getByRole("list", { name: "Demo personas" });
    await expect(
      within(personas)
        .getAllByRole("heading", { level: 2 })
        .map((heading) => heading.textContent),
    ).toEqual(["Cora", "Dr. Lee", "Omar", "Ava"]);
    await userEvent.click(
      canvas.getByRole("button", { name: "Sign in as Dr. Lee" }),
    );
    await expect(args.onSignIn).toHaveBeenCalledWith("dr-lee");
  },
};

/** A persona being signed in: its button shows the progress and every button waits. */
export const SigningIn: Story = {
  args: { pending: "omar" },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("button", { name: "Sign in as Omar" }),
    ).toHaveAttribute("aria-busy", "true");
    await expect(
      canvas.getByRole("button", { name: "Sign in as Cora" }),
    ).toBeDisabled();
  },
};

/** The sign-in failed (the BFF answered 502): the problem above the cards, which work again. */
export const SignInFailed: Story = {
  args: {
    notice: (
      <Alert variant="destructive" className="max-w-3xl">
        <AlertTitle>Omar could not be signed in</AlertTitle>
        <AlertDescription>
          The identity provider did not sign the persona in. Try again, or use
          the sign-in form.
        </AlertDescription>
      </Alert>
    ),
  },
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("alert")).toHaveTextContent(
      "Omar could not be signed in",
    );
    await expect(
      canvas.getByRole("button", { name: "Sign in as Omar" }),
    ).toBeEnabled();
  },
};
