import { setupServer } from "msw/node";
import { handlers } from "@/test/msw/handlers";

/**
 * The MSW server for the tests. src/test/setup.ts starts it before the tests of each file, resets its handlers after
 * every test and closes it at the end.
 */
export const server = setupServer(...handlers);
