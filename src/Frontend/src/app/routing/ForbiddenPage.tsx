import { Link } from "@tanstack/react-router";
import { ShieldXIcon } from "lucide-react";
import { EmptyState } from "@/shared/states/EmptyState";
import { Button } from "@/shared/ui/button";

interface ForbiddenPageProps {
  /** The screen the user tried to open, as the navigation names it ("Audit log"). */
  screen: string;
}

/**
 * The 403 page: the user is signed in but their role does not grant the screen's permission (ADR-018 §4). Shown in
 * place of the screen, at the same address, when a guard throws `ForbiddenError` (a deep link, or a link from
 * someone with another role). The navigation never offers such a screen.
 */
export function ForbiddenPage({ screen }: ForbiddenPageProps) {
  return (
    <EmptyState
      icon={ShieldXIcon}
      headingLevel={1}
      title="You do not have access to this page"
      description={
        <>
          Your role does not include {screen}. If you need it for your work, ask
          your operations manager for access. (Error 403)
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
