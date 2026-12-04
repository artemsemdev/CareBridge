import {
  keepPreviousData,
  useInfiniteQuery,
  useQuery,
} from "@tanstack/react-query";
import { getRouteApi, Link } from "@tanstack/react-router";
import { cn } from "cn";
import { CheckCheckIcon } from "lucide-react";
import {
  notificationListQueryOptions,
  unreadNotificationCountQueryOptions,
} from "@/features/notifications/api/notifications";
import { toNotificationListParams } from "@/features/notifications/center/inbox-search";
import { NotificationList } from "@/features/notifications/center/NotificationList";
import { useNotificationCenter } from "@/features/notifications/center/use-notification-center";
import { useMinuteClock } from "@/shared/hooks/use-minute-clock";
import { LoadingSkeleton } from "@/shared/states/LoadingSkeleton";
import { toProblemDetails } from "@/shared/states/problem";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import { Button } from "@/shared/ui/button";
import { Card } from "@/shared/ui/card";

const route = getRouteApi("/inbox");

const views = [
  { label: "All", unread: undefined },
  { label: "Unread", unread: true as const },
];

/**
 * The inbox (`/inbox`, #82), for `notifications.inbox` (every persona): the user's in-app notifications, newest first,
 * all or unread only (`?unread=true`), with "Load more" over the API's cursor. Each can be marked read or opened (which
 * marks it read); "Mark all read" marks the rest. The bell's panel shows the newest of the same list.
 */
export function InboxPage() {
  const search = route.useSearch();
  const unreadOnly = search.unread === true;
  const query = useInfiniteQuery({
    ...notificationListQueryOptions(toNotificationListParams(search)),
    placeholderData: keepPreviousData,
  });
  const count = useQuery(unreadNotificationCountQueryOptions());
  const center = useNotificationCenter();
  const now = useMinuteClock();
  const notifications = query.data?.pages.flatMap((page) => page.items) ?? [];
  // Unknown until the count arrives: neither "Everything is read" nor a disabled button that then fades in.
  const unreadCount =
    count.data === undefined ? undefined : Number(count.data.unreadCount);

  return (
    <div className="mx-auto flex w-full max-w-3xl flex-col gap-6">
      <header className="flex flex-wrap items-start justify-between gap-4">
        <div className="flex flex-col gap-1">
          <h1 className="text-3xl font-semibold tracking-tight">Inbox</h1>
          <p className="text-muted-foreground">
            Alerts and escalations sent to you, newest first.
            {unreadCount === undefined
              ? ""
              : unreadCount === 0
                ? " Everything is read."
                : ` ${String(unreadCount)} unread.`}
          </p>
        </div>
        {unreadCount !== undefined && (
          <Button
            variant="outline"
            disabled={unreadCount === 0 || center.markingAll}
            onClick={() => {
              void center.markAllRead();
            }}
          >
            <CheckCheckIcon aria-hidden="true" />
            Mark all read
          </Button>
        )}
      </header>

      <nav aria-label="Inbox views">
        <ul className="flex gap-1 border-b">
          {views.map((view) => {
            const active = (view.unread === true) === unreadOnly;
            return (
              <li key={view.label}>
                <Link
                  to="/inbox"
                  search={{ unread: view.unread }}
                  aria-current={active ? "page" : undefined}
                  className={cn(
                    "-mb-px inline-flex border-b-2 px-3 py-2 text-sm font-medium outline-none focus-visible:ring-2 focus-visible:ring-ring",
                    active
                      ? "border-primary text-foreground"
                      : "border-transparent text-muted-foreground hover:text-foreground",
                  )}
                >
                  {view.label}
                </Link>
              </li>
            );
          })}
        </ul>
      </nav>

      {query.isPending ? (
        <LoadingSkeleton
          variant="list"
          rows={4}
          label="Loading notifications…"
        />
      ) : query.isError && !query.isFetchNextPageError ? (
        <ProblemDetailsAlert
          problem={toProblemDetails(query.error)}
          action={
            <Button
              variant="outline"
              size="sm"
              onClick={() => {
                void query.refetch();
              }}
            >
              Try again
            </Button>
          }
        />
      ) : (
        <div className="flex flex-col gap-4">
          <Card className="gap-0 overflow-hidden py-0">
            <NotificationList
              notifications={notifications}
              now={now}
              headingLevel={2}
              pending={center.pending}
              onMarkRead={center.markRead}
              onOpen={center.open}
            />
          </Card>
          {query.hasNextPage && (
            <Button
              variant="outline"
              className="self-start"
              disabled={query.isFetchingNextPage}
              onClick={() => {
                void query.fetchNextPage();
              }}
            >
              {query.isFetchingNextPage ? "Loading more…" : "Load more"}
            </Button>
          )}
          {query.isFetchNextPageError && (
            <ProblemDetailsAlert problem={toProblemDetails(query.error)} />
          )}
        </div>
      )}
    </div>
  );
}
