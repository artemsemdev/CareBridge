import { useQueryClient } from "@tanstack/react-query";
import { useRouter } from "@tanstack/react-router";
import { useEffect } from "react";
import { startLiveUpdates } from "@/app/live/live-updates";
import type { Session } from "@/shared/auth/session";
import { liveConnectionFactory } from "@/shared/live";

/**
 * Real-time updates through the BFF's hub (#81) while a user is signed in: one connection per page, mounted once by
 * the root layout. Without a session it does nothing; signing out (a page load) or unmounting stops the connection.
 * See `startLiveUpdates` for what each push does.
 */
export function useLiveUpdates(session: Session): void {
  const queryClient = useQueryClient();
  const router = useRouter();
  const subject = session?.sub;

  useEffect(() => {
    if (subject === undefined) {
      return;
    }
    return startLiveUpdates({
      queryClient,
      connection: liveConnectionFactory.create(),
      // The history parses the query string of the link (`/alerts?caseId=...`) into the route's search params.
      navigate: (href) => {
        router.history.push(href);
      },
    });
  }, [subject, queryClient, router]);
}
