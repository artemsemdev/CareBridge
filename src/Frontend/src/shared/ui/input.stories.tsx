import type { Meta, StoryObj } from "@storybook/react-vite";
import { SearchIcon } from "lucide-react";
import { expect } from "storybook/test";
import { Input } from "@/shared/ui/input";
import {
  InputGroup,
  InputGroupAddon,
  InputGroupInput,
} from "@/shared/ui/input-group";
import { Textarea } from "@/shared/ui/textarea";

const meta = {
  title: "UI/Input",
  component: Input,
} satisfies Meta<typeof Input>;

export default meta;
type Story = StoryObj<typeof meta>;

/** The text inputs: plain, with an addon (the command palette's search field) and multi-line. */
export const TextInputs: Story = {
  render: () => (
    <div className="flex max-w-sm flex-col gap-4">
      <label className="flex flex-col gap-1.5 text-sm font-medium">
        Case number
        <Input placeholder="CB-1042" />
      </label>
      <InputGroup>
        <InputGroupAddon>
          <SearchIcon aria-hidden="true" />
        </InputGroupAddon>
        <InputGroupInput aria-label="Search cases" placeholder="Search…" />
      </InputGroup>
      <label className="flex flex-col gap-1.5 text-sm font-medium">
        Outreach note
        <Textarea placeholder="Called the patient; no answer." />
      </label>
    </div>
  ),
  play: async ({ canvas, userEvent }) => {
    const input = canvas.getByRole("textbox", { name: "Case number" });
    await userEvent.type(input, "CB-1042");
    await expect(input).toHaveValue("CB-1042");
    await userEvent.type(
      canvas.getByRole("textbox", { name: "Outreach note" }),
      "Left a voicemail.",
    );
    await expect(
      canvas.getByRole("textbox", { name: "Outreach note" }),
    ).toHaveValue("Left a voicemail.");
  },
};
