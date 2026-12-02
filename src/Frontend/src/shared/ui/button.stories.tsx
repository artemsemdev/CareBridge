import type { Meta, StoryObj } from "@storybook/react-vite";
import { PlusIcon, TrashIcon } from "lucide-react";
import { expect, fn } from "storybook/test";
import { Button } from "@/shared/ui/button";

const meta = {
  title: "UI/Button",
  component: Button,
  args: { children: "Create case", onClick: fn() },
  argTypes: {
    variant: {
      control: "select",
      options: [
        "default",
        "secondary",
        "outline",
        "ghost",
        "destructive",
        "link",
      ],
    },
    size: { control: "select", options: ["xs", "sm", "default", "lg"] },
  },
} satisfies Meta<typeof Button>;

export default meta;
type Story = StoryObj<typeof meta>;

export const Default: Story = {
  play: async ({ canvas, userEvent, args }) => {
    await userEvent.click(canvas.getByRole("button", { name: "Create case" }));
    await expect(args.onClick).toHaveBeenCalledOnce();
  },
};

/** Every variant and size, for the visual baselines. */
export const Variants: Story = {
  tags: ["visual"],
  render: (args) => (
    <div className="flex flex-col gap-4">
      <div className="flex flex-wrap items-center gap-2">
        <Button {...args}>Primary</Button>
        <Button {...args} variant="secondary">
          Secondary
        </Button>
        <Button {...args} variant="outline">
          Outline
        </Button>
        <Button {...args} variant="ghost">
          Ghost
        </Button>
        <Button {...args} variant="destructive">
          <TrashIcon aria-hidden="true" />
          Delete
        </Button>
        <Button {...args} variant="link">
          Link
        </Button>
      </div>
      <div className="flex flex-wrap items-center gap-2">
        <Button {...args} size="xs">
          Extra small
        </Button>
        <Button {...args} size="sm">
          Small
        </Button>
        <Button {...args}>Default</Button>
        <Button {...args} size="lg">
          Large
        </Button>
        <Button {...args} size="icon" aria-label="Add">
          <PlusIcon aria-hidden="true" />
        </Button>
        <Button {...args} disabled>
          Disabled
        </Button>
      </div>
    </div>
  ),
};

export const Disabled: Story = {
  args: { disabled: true },
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("button")).toBeDisabled();
  },
};
