# Features

One folder per bounded context, named after the context in kebab-case: `care-management`, `monitoring`,
`coordination`, `notifications`, `audit`, `insights` ([ADR-014](../../../../docs/decisions/014-right-sized-service-decomposition.md)).
A feature folder holds everything its screens need: components, hooks, forms and schemas, its API calls, and the tests
next to the files they test (`*.test.ts(x)`).

```text
src/features/
└── care-management/
    ├── components/
    ├── hooks/
    ├── api/
    ├── testing/        Test-only code: MSW handlers and synthetic data factories (see src/test/msw/handlers.ts)
    └── index.ts        The feature's public surface
```

Rules:

- A feature imports from `@/shared/...` and from other features only through their `index.ts`.
- `@/shared/...` never imports from a feature.
- Code moves to `src/shared` only when a second feature needs it.

The first feature folder arrives with the first context screen (M3). Until then this folder is empty.
