import { Link, useLocation } from "@tanstack/react-router";
import { MapPinOffIcon } from "lucide-react";
import { EmptyState } from "@/shared/states/EmptyState";
import { Button } from "@/shared/ui/button";

/**
 * The 404 page: no route matches the address. The router renders it inside the shell (the root route's
 * `notFoundComponent`), so the navigation stays usable. The BFF serves index.html for every path without a file
 * extension, so the SPA, not the server, decides what is missing.
 */
export function NotFoundPage() {
  const pathname = useLocation({ select: (location) => location.pathname });
  return (
    <EmptyState
      icon={MapPinOffIcon}
      headingLevel={1}
      title="Page not found"
      description={
        <>
          There is no page at{" "}
          <code className="font-mono break-all">{pathname}</code>. Check the
          address, or go back to Home. (Error 404)
        </>
      }
      action={
        <Button asChild>
          <Link to="/">Go to Home</Link>
        </Button>
      }
    />
  );
}
