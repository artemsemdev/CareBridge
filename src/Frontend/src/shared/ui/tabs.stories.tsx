import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/shared/ui/tabs";

const meta = {
  title: "UI/Tabs",
  component: Tabs,
} satisfies Meta<typeof Tabs>;

export default meta;
type Story = StoryObj<typeof meta>;

function Sections({ variant }: { variant: "default" | "line" }) {
  return (
    <Tabs defaultValue="overview" className="max-w-xl">
      <TabsList variant={variant} aria-label="Sections">
        <TabsTrigger value="overview">Overview</TabsTrigger>
        <TabsTrigger value="plan">Care plan</TabsTrigger>
        <TabsTrigger value="tasks" disabled>
          Tasks
        </TabsTrigger>
        <TabsTrigger value="audit">Audit</TabsTrigger>
      </TabsList>
      <TabsContent value="overview" className="text-sm">
        The case at a glance.
      </TabsContent>
      <TabsContent value="plan" className="text-sm">
        The milestones of the care plan.
      </TabsContent>
      <TabsContent value="tasks" className="text-sm">
        Follow-up tasks.
      </TabsContent>
      <TabsContent value="audit" className="text-sm">
        Who did what, and when.
      </TabsContent>
    </Tabs>
  );
}

/** The segmented control: the arrow keys move between the tabs (skipping a disabled one) and select them. */
export const Segmented: Story = {
  render: () => <Sections variant="default" />,
  play: async ({ canvas, userEvent }) => {
    const overview = canvas.getByRole("tab", { name: "Overview" });
    await expect(overview).toHaveAttribute("aria-selected", "true");
    await expect(canvas.getByRole("tabpanel")).toHaveTextContent(
      "The case at a glance.",
    );

    await userEvent.click(overview);
    await userEvent.keyboard("{ArrowRight}");
    const plan = canvas.getByRole("tab", { name: "Care plan" });
    await expect(plan).toHaveFocus();
    await expect(plan).toHaveAttribute("aria-selected", "true");
    await userEvent.keyboard("{ArrowRight}");
    await expect(canvas.getByRole("tab", { name: "Audit" })).toHaveFocus();
    await userEvent.keyboard("{Home}");
    await expect(overview).toHaveFocus();
  },
};

/** The underlined tabs for the sections of a page, such as a case. */
export const Line: Story = {
  render: () => <Sections variant="line" />,
  play: async ({ canvas, userEvent }) => {
    await userEvent.click(canvas.getByRole("tab", { name: "Care plan" }));
    await expect(canvas.getByRole("tabpanel")).toHaveTextContent(
      "The milestones of the care plan.",
    );
  },
};
