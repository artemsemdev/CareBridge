# Shared

Code used by more than one feature. Nothing here imports from `src/features`.

| Folder     | Holds                                                                                                    | Filled by |
| ---------- | -------------------------------------------------------------------------------------------------------- | --------- |
| `ui/`      | Design-system components: the shadcn/ui primitives (owned here, see `components.json`) and the badges    | #52       |
| `layout/`  | The app shell (sidebar, header, user menu, breadcrumbs, command palette) and `navigation.ts`             | #52       |
| `states/`  | Loading skeletons, empty states, the error boundary and the ProblemDetails alert                         | #52       |
| `theme/`   | Light and dark theme: `ThemeProvider`, `useTheme`, the theme menu, the token contrast check              | #52       |
| `auth/`    | The signed-in user (`/bff/user`), the ADR-018 permissions, the demo personas                             | #52, #54  |
| `hooks/`   | React hooks shared by components (`useIsMobile`)                                                         | #52       |
| `api/`     | The typed API client generated from the OpenAPI documents, ProblemDetails handling, query helpers        | #53       |
| `live/`    | The live connection to the BFF's hub: the push payloads, the connection, its state, the polling fallback | #81       |
| `lib/`     | Framework-free helpers (formatting, dates, small utilities)                                              | as needed |
| `testing/` | Test-only helpers for shared code (jsdom stubs for the browser APIs Radix UI needs)                      | #52       |

The design system, the tokens, theming and the shell are described in the app's README, "Design system".
