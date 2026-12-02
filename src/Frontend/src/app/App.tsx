import { AppProviders } from "@/app/providers/AppProviders";

/**
 * Root component. A placeholder until the app shell (#52) and the routes (#54) replace the page content.
 */
export function App() {
  return (
    <AppProviders>
      <main className="mx-auto flex min-h-dvh max-w-2xl flex-col justify-center gap-3 px-6 py-16">
        <h1 className="text-4xl font-semibold tracking-tight text-slate-900">
          CareBridge
        </h1>
        <p className="text-lg text-slate-700">v2 walking skeleton</p>
      </main>
    </AppProviders>
  );
}
