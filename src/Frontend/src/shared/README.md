# Shared

Code used by more than one feature. Nothing here imports from `src/features`.

| Folder | Holds                                                                                             | Filled by |
| ------ | ------------------------------------------------------------------------------------------------- | --------- |
| `ui/`  | Design-system components (shadcn/ui primitives, layout, the app shell)                            | #52       |
| `api/` | The typed API client generated from the OpenAPI documents, ProblemDetails handling, query helpers | #53       |
| `lib/` | Framework-free helpers (formatting, dates, small utilities)                                       | as needed |

The folders are created by the issues that fill them.
