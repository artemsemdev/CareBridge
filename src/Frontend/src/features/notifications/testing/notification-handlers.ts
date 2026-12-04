// Test-only: MSW handlers that behave like the Notifications API on the BFF route (/api/notifications/v1/...), over
// synthetic notifications of the signed-in user. The rules (newest first, the unread filter, the cursor, the idempotent
// mark read that keeps the first readAt, mark all read and its count, 404 for an unknown id) are written out here from
// the notifications README ("API"), not imported from the screen.
import { http, HttpResponse } from "msw";
import type { HttpHandler } from "msw";
import type {
  NotificationResponse,
  PagedResponseOfNotificationResponse,
} from "@/shared/api/generated/notifications";
import {
  problemResponse,
  rejectWithoutCsrfHeader,
} from "@/shared/api/testing/bff";

/**
 * A stateful fake of the inbox for one test (`server.use(...fake.handlers())`): the notifications of the signed-in
 * user, newest first. `receive` adds one, as the alert consumer would. Every request is recorded.
 */
export class NotificationApiFake {
  notifications: NotificationResponse[];
  readonly listRequests: URL[] = [];
  readonly markReadCalls: string[] = [];
  markAllCalls = 0;
  countRequests = 0;

  constructor(notifications: readonly NotificationResponse[] = []) {
    this.notifications = notifications.map((notification) => ({
      ...notification,
    }));
  }

  get(id: string): NotificationResponse | undefined {
    return this.notifications.find((notification) => notification.id === id);
  }

  /** A new notification for the user. */
  receive(notification: NotificationResponse): void {
    this.notifications.push({ ...notification });
  }

  handlers(): HttpHandler[] {
    return [
      http.get(
        /\/api\/notifications\/v1\/notifications:countUnread$/,
        ({ request }) =>
          this.guard(request, () => {
            this.countRequests += 1;
            return HttpResponse.json({
              unreadCount: this.notifications.filter((n) => !n.isRead).length,
            });
          }),
      ),
      http.post(
        /\/api\/notifications\/v1\/notifications:markAllRead$/,
        ({ request }) =>
          this.guard(request, () => {
            this.markAllCalls += 1;
            const now = new Date().toISOString();
            const unread = this.notifications.filter((n) => !n.isRead);
            for (const notification of unread) {
              Object.assign(notification, { isRead: true, readAt: now });
            }
            return HttpResponse.json({ markedCount: unread.length });
          }),
      ),
      http.post(
        /\/api\/notifications\/v1\/notifications\/[^/:]+:markRead$/,
        ({ request }) =>
          this.guard(request, () => {
            const [id = ""] = lastSegment(request).split(":");
            this.markReadCalls.push(id);
            const notification = this.get(id);
            if (notification === undefined) {
              return problemResponse(404, { title: "Not Found" });
            }
            if (!notification.isRead) {
              Object.assign(notification, {
                isRead: true,
                readAt: new Date().toISOString(),
              });
            }
            return HttpResponse.json(notification);
          }),
      ),
      http.get(
        /\/api\/notifications\/v1\/notifications\/[^/:]+$/,
        ({ request }) =>
          this.guard(request, () => {
            const notification = this.get(lastSegment(request));
            return notification === undefined
              ? problemResponse(404, { title: "Not Found" })
              : HttpResponse.json(notification);
          }),
      ),
      http.get("/api/notifications/v1/notifications", ({ request }) =>
        this.guard(request, () => this.list(new URL(request.url))),
      ),
    ];
  }

  private guard(request: Request, answer: () => Response): Response {
    return rejectWithoutCsrfHeader(request) ?? answer();
  }

  private list(url: URL): Response {
    this.listRequests.push(url);
    const query = url.searchParams;
    const unread = query.get("unread");
    const pageSize = Number(query.get("pageSize") ?? "25");
    if (!Number.isInteger(pageSize) || pageSize < 1 || pageSize > 100) {
      return problemResponse(400, {
        errors: { pageSize: ["The page size must be from 1 to 100."] },
      });
    }
    const matching = this.notifications
      .filter(
        (notification) =>
          unread === null || (unread === "true") === !notification.isRead,
      )
      .sort(
        (a, b) =>
          Date.parse(b.createdAt) - Date.parse(a.createdAt) ||
          b.id.localeCompare(a.id),
      );
    const start = Number(query.get("cursor") ?? "0");
    const hasMore = start + pageSize < matching.length;
    return HttpResponse.json<PagedResponseOfNotificationResponse>({
      items: matching.slice(start, start + pageSize),
      nextCursor: hasMore ? String(start + pageSize) : null,
      hasMore,
    });
  }
}

function lastSegment(request: Request): string {
  return new URL(request.url).pathname.split("/").at(-1) ?? "";
}

const emptyInbox = new NotificationApiFake().handlers();

/**
 * The feature's default handlers, for every test that does not serve its own fake: an empty inbox, so the bell and the
 * Inbox counter start at zero (count, list and mark all read). One notification (`GET /v1/notifications/{id}`) and mark
 * read are left to the generated handlers, which answer with the OpenAPI example: the live updates tests (#81) toast it.
 */
export const notificationHandlers: HttpHandler[] = [
  emptyInbox[0],
  emptyInbox[1],
  emptyInbox[4],
].filter((handler) => handler !== undefined);
