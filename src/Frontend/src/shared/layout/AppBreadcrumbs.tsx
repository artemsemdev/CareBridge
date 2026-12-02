import { Fragment } from "react";
import { linkClickHandler } from "@/shared/layout/link-navigation";
import {
  Breadcrumb,
  BreadcrumbItem,
  BreadcrumbLink,
  BreadcrumbList,
  BreadcrumbPage,
  BreadcrumbSeparator,
} from "@/shared/ui/breadcrumb";

/** One step of the breadcrumb trail. The last one is the current page and gets no link. */
export interface BreadcrumbEntry {
  label: string;
  href?: string;
}

/** The trail from the top of the app to the current page, in the header. */
export function AppBreadcrumbs({
  items,
  onNavigate,
}: {
  items: readonly BreadcrumbEntry[];
  /** Follows a link with the router; without it the links load the page. */
  onNavigate?: ((href: string) => void) | undefined;
}) {
  if (items.length === 0) {
    return null;
  }
  const lastIndex = items.length - 1;
  return (
    <Breadcrumb aria-label="Breadcrumb">
      <BreadcrumbList>
        {items.map((item, index) => (
          <Fragment key={`${String(index)}-${item.label}`}>
            {index > 0 && <BreadcrumbSeparator />}
            <BreadcrumbItem>
              {index === lastIndex || item.href === undefined ? (
                <BreadcrumbPage>{item.label}</BreadcrumbPage>
              ) : (
                <BreadcrumbLink
                  href={item.href}
                  onClick={linkClickHandler(onNavigate)}
                >
                  {item.label}
                </BreadcrumbLink>
              )}
            </BreadcrumbItem>
          </Fragment>
        ))}
      </BreadcrumbList>
    </Breadcrumb>
  );
}
