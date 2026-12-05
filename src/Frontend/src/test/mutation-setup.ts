// Runs after setup.ts in the mutation tests only (vitest.mutation.config.ts, #95). StrykerJS runs the tests on
// instrumented sources in several processes at once, so the first query of a file, which waits for its route's code,
// takes longer than in `pnpm test`. A query that times out there would fail Stryker's initial test run, which must be
// green, so the mutation tests wait longer than the 3 s of setup.ts.
import { configure } from "@testing-library/react";

configure({ asyncUtilTimeout: 6000 });
