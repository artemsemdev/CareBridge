import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn } from "storybook/test";
import {
  Command,
  CommandEmpty,
  CommandGroup,
  CommandInput,
  CommandItem,
  CommandList,
} from "@/shared/ui/command";

const onSelect = fn();

const meta = {
  title: "UI/Command",
  component: Command,
} satisfies Meta<typeof Command>;

export default meta;
type Story = StoryObj<typeof meta>;

/** The searchable list behind the command palette (Shell/AppShell, "Command palette"). */
export const Filter: Story = {
  render: () => (
    <Command label="Find a case" className="max-w-sm rounded-xl border">
      <CommandInput placeholder="Find a case…" />
      <CommandList>
        <CommandEmpty>No matching cases.</CommandEmpty>
        <CommandGroup heading="Recent cases">
          <CommandItem onSelect={onSelect}>CB-1042 · Heart failure</CommandItem>
          <CommandItem onSelect={onSelect}>CB-1043 · COPD</CommandItem>
          <CommandItem onSelect={onSelect}>
            CB-1051 · Hip replacement
          </CommandItem>
        </CommandGroup>
      </CommandList>
    </Command>
  ),
  play: async ({ canvas, userEvent }) => {
    const input = canvas.getByRole("combobox", { name: "Find a case" });
    await userEvent.type(input, "sepsis");
    await expect(canvas.getByText("No matching cases.")).toBeVisible();

    await userEvent.clear(input);
    await userEvent.type(input, "copd");
    await expect(canvas.getAllByRole("option")).toHaveLength(1);
    await userEvent.keyboard("{Enter}");
    await expect(onSelect).toHaveBeenCalledWith("CB-1043 · COPD");
  },
};
