import { HeartHandshakeIcon, OctagonAlertIcon } from "lucide-react";
import type { MouseEvent } from "react";
import { linkClickHandler } from "@/shared/layout/link-navigation";
import { groupNavigation, toNavCount } from "@/shared/layout/navigation";
import type { NavCounts, NavItem } from "@/shared/layout/navigation";
import {
  Sidebar,
  SidebarContent,
  SidebarFooter,
  SidebarGroup,
  SidebarGroupContent,
  SidebarGroupLabel,
  SidebarHeader,
  SidebarMenu,
  SidebarMenuBadge,
  SidebarMenuButton,
  SidebarMenuItem,
  SidebarRail,
  useSidebar,
} from "@/shared/ui/sidebar";

interface AppSidebarProps {
  items: readonly NavItem[];
  activeId: NavItem["id"] | undefined;
  counts: NavCounts;
  /** Follows a link with the router; without it the links load the page. */
  onNavigate: ((href: string) => void) | undefined;
}

/** Formats a counter for the badge: 120 shows as "99+". */
function formatCount(count: number): string {
  return count > 99 ? "99+" : String(count);
}

/**
 * The sidebar: the app's name and the navigation the user may see, grouped, with counters. It collapses to icons on
 * desktop (the header's toggle button, or ⌘B / Ctrl+B) and becomes a sheet on small screens.
 */
export function AppSidebar({
  items,
  activeId,
  counts,
  onNavigate,
}: AppSidebarProps) {
  const { isMobile, setOpenMobile } = useSidebar();
  const followLink = linkClickHandler(onNavigate);
  // On small screens the sidebar is a sheet over the page: close it once a link is followed, since a router
  // navigation, unlike a page load, leaves it open.
  const onLinkClick = (event: MouseEvent<HTMLAnchorElement>) => {
    followLink(event);
    if (isMobile) {
      setOpenMobile(false);
    }
  };
  return (
    <Sidebar collapsible="icon">
      <SidebarHeader>
        <SidebarMenu>
          <SidebarMenuItem>
            <SidebarMenuButton size="lg" asChild>
              <a href="/" onClick={onLinkClick}>
                <span className="flex aspect-square size-8 items-center justify-center rounded-lg bg-sidebar-primary text-sidebar-primary-foreground">
                  <HeartHandshakeIcon aria-hidden="true" className="size-4" />
                </span>
                <span className="flex flex-col leading-tight">
                  <span className="font-semibold">CareBridge</span>
                  <span className="text-xs text-muted-foreground">
                    Care coordination
                  </span>
                </span>
              </a>
            </SidebarMenuButton>
          </SidebarMenuItem>
        </SidebarMenu>
      </SidebarHeader>
      <SidebarContent>
        <nav aria-label="Main">
          {groupNavigation(items).map(({ group, label, items: groupItems }) => (
            <SidebarGroup key={group}>
              <SidebarGroupLabel className="text-muted-foreground">
                {label}
              </SidebarGroupLabel>
              <SidebarGroupContent>
                <SidebarMenu>
                  {groupItems.map((item) => {
                    const {
                      count,
                      urgent = 0,
                      description,
                    } = toNavCount(counts[item.id]);
                    const hasCount = count > 0 || urgent > 0;
                    const isActive = item.id === activeId;
                    return (
                      <SidebarMenuItem key={item.id}>
                        <SidebarMenuButton
                          asChild
                          isActive={isActive}
                          tooltip={item.label}
                        >
                          <a
                            href={item.href}
                            onClick={onLinkClick}
                            aria-current={isActive ? "page" : undefined}
                            data-tour={`nav-${item.id}`}
                          >
                            <item.icon aria-hidden="true" />
                            <span>
                              {item.label}
                              {hasCount && (
                                <span className="sr-only">
                                  {" "}
                                  ({description ?? count})
                                </span>
                              )}
                            </span>
                          </a>
                        </SidebarMenuButton>
                        {hasCount && (
                          <SidebarMenuBadge
                            aria-hidden="true"
                            className="gap-1 bg-sidebar-accent"
                          >
                            {/* The urgent part first, solid critical with an icon, so it is not only a colour. */}
                            {urgent > 0 && (
                              <span
                                data-urgent=""
                                className="inline-flex items-center gap-0.5 rounded-sm bg-status-critical px-1 text-status-critical-foreground"
                              >
                                <OctagonAlertIcon className="size-3" />
                                {formatCount(urgent)}
                              </span>
                            )}
                            {formatCount(count)}
                          </SidebarMenuBadge>
                        )}
                      </SidebarMenuItem>
                    );
                  })}
                </SidebarMenu>
              </SidebarGroupContent>
            </SidebarGroup>
          ))}
        </nav>
      </SidebarContent>
      <SidebarFooter>
        <p className="px-2 text-xs text-muted-foreground group-data-[collapsible=icon]:hidden">
          Synthetic data only
        </p>
      </SidebarFooter>
      <SidebarRail />
    </Sidebar>
  );
}
