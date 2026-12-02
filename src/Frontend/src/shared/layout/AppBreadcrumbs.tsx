import { Fragment } from "react";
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
}: {
  items: readonly BreadcrumbEntry[];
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
                <BreadcrumbLink href={item.href}>{item.label}</BreadcrumbLink>
              )}
            </BreadcrumbItem>
          </Fragment>
        ))}
      </BreadcrumbList>
    </Breadcrumb>
  );
}
