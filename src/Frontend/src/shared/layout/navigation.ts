import {
  BellIcon,
  CalendarDaysIcon,
  ChartColumnIcon,
  ClipboardListIcon,
  FolderHeartIcon,
  HouseIcon,
  ScrollTextIcon,
  SettingsIcon,
  SirenIcon,
} from "lucide-react";
import type { LucideIcon } from "lucide-react";
import type { CurrentUser, Permission, Role } from "@/shared/auth/types";

/**
 * The app's navigation: one entry per top-level screen, with the permission (ADR-018 §4) a user needs to see it. The
 * sidebar and the command palette show the entries the user may see (`visibleNavigation`); the routing guards of #54
 * use the same entries, so a screen and its link always need the same permission.
 */
export interface NavItem {
  id: NavItemId;
  label: string;
  href: string;
  icon: LucideIcon;
  /** The permission needed to see the item; `null` for screens every signed-in user may open. */
  permission: Permission | null;
  group: NavGroup;
  /** Extra words the command palette matches ("triage" finds Alerts). */
  keywords?: readonly string[];
}

export type NavItemId =
  | "home"
  | "inbox"
  | "cases"
  | "alerts"
  | "tasks"
  | "appointments"
  | "insights"
  | "audit"
  | "admin";

export type NavGroup = "workspace" | "care" | "oversight" | "administration";

/**
 * A counter with more to say than a number: the open alerts, of which some are critical. The badge shows `urgent`
 * first, in the critical colour with an icon, then `count`; a screen reader hears `description` after the item's name.
 */
export interface NavCount {
  count: number;
  /** How many of `count` are urgent (critical alerts): shown prominently. */
  urgent?: number;
  /** What the counter means, after the item's name: "7 open, 2 critical". Default: the count. */
  description?: string;
}

/** The counters shown next to the items (open alerts, unread notifications, ...), by item. */
export type NavCounts = Partial<Record<NavItemId, number | NavCount>>;

/** A counter in its full form: a plain number is a count without urgent items. */
export function toNavCount(value: number | NavCount | undefined): NavCount {
  if (value === undefined) {
    return { count: 0 };
  }
  return typeof value === "number" ? { count: value } : value;
}

export const navGroupLabels: Record<NavGroup, string> = {
  workspace: "Workspace",
  care: "Care",
  oversight: "Oversight",
  administration: "Administration",
};

export const navigation: readonly NavItem[] = [
  {
    id: "home",
    label: "Home",
    href: "/",
    icon: HouseIcon,
    permission: null,
    group: "workspace",
  },
  {
    id: "inbox",
    label: "Inbox",
    href: "/inbox",
    icon: BellIcon,
    permission: "notifications.inbox",
    group: "workspace",
    keywords: ["notifications", "messages"],
  },
  {
    id: "cases",
    label: "Cases",
    href: "/cases",
    icon: FolderHeartIcon,
    permission: "cases.read",
    group: "care",
    keywords: ["patients", "caseload", "care plans"],
  },
  {
    id: "alerts",
    label: "Alerts",
    href: "/alerts",
    icon: SirenIcon,
    permission: "alerts.read",
    group: "care",
    keywords: ["triage", "escalations", "observations"],
  },
  {
    id: "tasks",
    label: "Tasks",
    href: "/tasks",
    icon: ClipboardListIcon,
    permission: "coordination.read",
    group: "care",
    keywords: ["work queue", "outreach"],
  },
  {
    id: "appointments",
    label: "Appointments",
    href: "/appointments",
    icon: CalendarDaysIcon,
    permission: "coordination.read",
    group: "care",
    keywords: ["schedule", "follow-up"],
  },
  {
    id: "insights",
    label: "Insights",
    href: "/insights",
    icon: ChartColumnIcon,
    permission: "insights.read",
    group: "oversight",
    keywords: ["dashboard", "metrics", "sla"],
  },
  {
    id: "audit",
    label: "Audit log",
    href: "/audit",
    icon: ScrollTextIcon,
    permission: "audit.read",
    group: "oversight",
    keywords: ["compliance", "hash chain"],
  },
  {
    id: "admin",
    label: "Configuration",
    href: "/admin",
    icon: SettingsIcon,
    permission: "admin.config",
    group: "administration",
    keywords: ["templates", "thresholds", "settings"],
  },
];

/** The items the user may see, in their configured order. A signed-out visitor (`null`) sees none. */
export function visibleNavigation(
  user: CurrentUser | null,
  items: readonly NavItem[] = navigation,
): NavItem[] {
  if (user === null) {
    return [];
  }
  return items.filter(
    (item) =>
      item.permission === null || user.permissions.includes(item.permission),
  );
}

/**
 * The screen each role lands on when it opens the app (`/`), by its first role (#87): the operations manager's work is
 * the operations dashboard, so `/` takes him there. Every other role lands on Home, the screen its sign-in returns to.
 * A landing screen is a default view, not access: the user's permissions still decide (`landingNavItem`).
 */
export const landingByRole: Readonly<Partial<Record<Role, NavItemId>>> = {
  OpsManager: "insights",
};

/**
 * The item the user lands on at `/`: their role's landing screen when they may open it, else Home. `undefined` for a
 * signed-out visitor, who stays on the signed-out home page.
 */
export function landingNavItem(
  user: CurrentUser | null,
  items: readonly NavItem[] = navigation,
): NavItem | undefined {
  const visible = visibleNavigation(user, items);
  const role = user?.roles[0];
  const landing = role === undefined ? undefined : landingByRole[role];
  return (
    visible.find((item) => item.id === landing) ??
    visible.find((item) => item.id === "home")
  );
}

/** The items grouped for display, in the order of `navGroupLabels`; empty groups are left out. */
export function groupNavigation(
  items: readonly NavItem[],
): { group: NavGroup; label: string; items: NavItem[] }[] {
  return (Object.keys(navGroupLabels) as NavGroup[])
    .map((group) => ({
      group,
      label: navGroupLabels[group],
      items: items.filter((item) => item.group === group),
    }))
    .filter((entry) => entry.items.length > 0);
}

/** The item whose screen contains `path`: the longest matching `href`, so /cases/42 selects Cases, not Home. */
export function activeNavItem(
  items: readonly NavItem[],
  path: string,
): NavItem | undefined {
  return items
    .filter(
      (item) =>
        path === item.href ||
        (item.href !== "/" && path.startsWith(`${item.href}/`)),
    )
    .sort((a, b) => b.href.length - a.href.length)[0];
}
