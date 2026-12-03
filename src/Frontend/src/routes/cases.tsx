import { createFileRoute } from "@tanstack/react-router";
import { requireNavAccess } from "@/app/routing/guards";

/**
 * `/cases/*`: the layout of the Care Management screens, the case list (`cases.index.tsx`) and a case
 * (`cases.$caseId.tsx`). Its guard covers both (`cases.read`), and its breadcrumb is the first step of both. It renders
 * no markup of its own: without a component, the router renders the matched child.
 */
export const Route = createFileRoute("/cases")({
  staticData: { breadcrumb: "Cases" },
  beforeLoad: (options) => requireNavAccess("cases", options),
});
