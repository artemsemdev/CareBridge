// Test-only: the Coordination feature's default MSW handlers. src/test/msw/handlers.ts registers them before the
// generated ones, so every test starts with no tasks and no appointments, and the sidebar's Tasks counter at zero. A
// test that needs data serves its own fake: `server.use(...new TaskApiFake(sampleTasks).handlers())`.
import type { HttpHandler } from "msw";
import { appointmentHandlers } from "@/features/coordination/testing/appointment-handlers";
import { taskHandlers } from "@/features/coordination/testing/task-handlers";

export const coordinationHandlers: HttpHandler[] = [
  ...taskHandlers,
  ...appointmentHandlers,
];
