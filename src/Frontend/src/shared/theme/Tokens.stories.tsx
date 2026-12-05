import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";

/**
 * The design tokens of src/app/index.css, each text color on the surface it is meant for. axe's color-contrast rule
 * checks every sample here in both themes (the storybook and storybook-dark test projects), on top of the computed
 * check in src/shared/theme/tokens.test.ts.
 */
function TokenSheet() {
  const surfaces = [
    ["bg-background text-foreground", "Foreground on background"],
    ["bg-card text-card-foreground border", "Card"],
    ["bg-popover text-popover-foreground border", "Popover"],
    ["bg-primary text-primary-foreground", "Primary"],
    ["bg-secondary text-secondary-foreground", "Secondary"],
    ["bg-muted text-muted-foreground", "Muted foreground on muted"],
    ["bg-accent text-accent-foreground", "Accent"],
    ["bg-destructive text-destructive-foreground", "Destructive"],
    ["bg-sidebar text-sidebar-foreground border", "Sidebar"],
  ] as const;
  const statuses = [
    ["critical", "Critical"],
    ["high", "High"],
    ["medium", "Medium"],
    ["info", "Informational"],
    ["success", "Success"],
  ] as const;
  const solid = {
    critical: "bg-status-critical text-status-critical-foreground",
    high: "bg-status-high text-status-high-foreground",
    medium: "bg-status-medium text-status-medium-foreground",
    info: "bg-status-info text-status-info-foreground",
    success: "bg-status-success text-status-success-foreground",
  } as const;
  const muted = {
    critical: "bg-status-critical-muted text-status-critical",
    high: "bg-status-high-muted text-status-high",
    medium: "bg-status-medium-muted text-status-medium",
    info: "bg-status-info-muted text-status-info",
    success: "bg-status-success-muted text-status-success",
  } as const;
  const charts = [
    "bg-chart-1",
    "bg-chart-2",
    "bg-chart-3",
    "bg-chart-4",
    "bg-chart-5",
  ] as const;

  return (
    <div className="flex max-w-4xl flex-col gap-8">
      <section className="flex flex-col gap-3">
        <h2 className="text-lg font-semibold">Surfaces and text</h2>
        <div className="grid grid-cols-2 gap-3 sm:grid-cols-3">
          {surfaces.map(([classes, label]) => (
            <div key={label} className={`rounded-lg p-3 text-sm ${classes}`}>
              {label}
            </div>
          ))}
        </div>
        <p className="text-sm text-muted-foreground">
          Muted foreground on background ·{" "}
          <span className="text-primary">Primary text</span> ·{" "}
          <span className="text-destructive">Destructive text</span>
        </p>
      </section>

      <section className="flex flex-col gap-3">
        <h2 className="text-lg font-semibold">Status</h2>
        <div className="grid grid-cols-2 gap-3 text-sm sm:grid-cols-5">
          {statuses.map(([tone, label]) => (
            <div key={tone} className="flex flex-col gap-2">
              <div className={`rounded-lg p-2 font-medium ${solid[tone]}`}>
                {label}
              </div>
              <div className={`rounded-lg p-2 font-medium ${muted[tone]}`}>
                {label}
              </div>
            </div>
          ))}
        </div>
      </section>

      <section className="flex flex-col gap-3">
        <h2 className="text-lg font-semibold">Charts</h2>
        <div className="flex h-24 items-end gap-3" aria-hidden="true">
          {charts.map((chart, index) => (
            <div
              key={chart}
              className={`w-12 rounded-t-md ${chart}`}
              style={{ height: `${String(40 + index * 12)}%` }}
            />
          ))}
        </div>
      </section>

      <section className="flex flex-col gap-3">
        <h2 className="text-lg font-semibold">Typography and radius</h2>
        <p className="text-3xl font-semibold tracking-tight">Heading 3xl</p>
        <p className="text-xl font-semibold">Heading xl</p>
        <p className="text-base">Body text in Geist, the base size.</p>
        <p className="font-mono text-sm">CB-1042 · trace 4bf92f3577b34da6</p>
        <div className="flex gap-3" aria-hidden="true">
          {["rounded-sm", "rounded-md", "rounded-lg", "rounded-xl"].map(
            (radius) => (
              <div
                key={radius}
                className={`size-12 border-2 border-primary ${radius}`}
              />
            ),
          )}
        </div>
      </section>
    </div>
  );
}

const meta = {
  title: "Foundations/Design tokens",
  component: TokenSheet,
} satisfies Meta<typeof TokenSheet>;

export default meta;
type Story = StoryObj<typeof meta>;

export const Overview: Story = {
  tags: ["visual"],
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("heading", { name: "Surfaces and text" }),
    ).toBeVisible();
  },
};
