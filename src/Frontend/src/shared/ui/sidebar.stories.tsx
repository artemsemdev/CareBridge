import type { Meta, StoryObj } from "@storybook/react-vite";
import { FolderHeartIcon, SirenIcon } from "lucide-react";
import { expect } from "storybook/test";
import {
  Sidebar,
  SidebarContent,
  SidebarGroup,
  SidebarGroupLabel,
  SidebarMenu,
  SidebarMenuBadge,
  SidebarMenuButton,
  SidebarMenuItem,
  SidebarMenuSkeleton,
  SidebarProvider,
} from "@/shared/ui/sidebar";
import { TooltipProvider } from "@/shared/ui/tooltip";

const meta = {
  title: "UI/Sidebar",
  component: Sidebar,
  parameters: { layout: "fullscreen" },
} satisfies Meta<typeof Sidebar>;

export default meta;
type Story = StoryObj<typeof meta>;

/** The primitives the shell's sidebar (Shell/AppShell) is built from, including the loading placeholder. */
export const Primitives: Story = {
  render: () => (
    <TooltipProvider>
      <SidebarProvider>
        <Sidebar collapsible="none">
          <SidebarContent>
            <nav aria-label="Example">
              <SidebarGroup>
                <SidebarGroupLabel className="text-muted-foreground">
                  Care
                </SidebarGroupLabel>
                <SidebarMenu>
                  <SidebarMenuItem>
                    <SidebarMenuButton isActive>
                      <FolderHeartIcon aria-hidden="true" />
                      <span>Cases</span>
                    </SidebarMenuButton>
                  </SidebarMenuItem>
                  <SidebarMenuItem>
                    <SidebarMenuButton>
                      <SirenIcon aria-hidden="true" />
                      <span>Alerts</span>
                    </SidebarMenuButton>
                    <SidebarMenuBadge aria-hidden="true">4</SidebarMenuBadge>
                  </SidebarMenuItem>
                  <SidebarMenuItem>
                    <SidebarMenuSkeleton showIcon aria-hidden="true" />
                  </SidebarMenuItem>
                </SidebarMenu>
              </SidebarGroup>
            </nav>
          </SidebarContent>
        </Sidebar>
      </SidebarProvider>
    </TooltipProvider>
  ),
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("button", { name: "Cases" })).toBeVisible();
  },
};
