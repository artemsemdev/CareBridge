import { toast } from "sonner";
import { devFixtureUser } from "@/app/dev-user";
import { HomePage } from "@/app/HomePage";
import { AppProviders } from "@/app/providers/AppProviders";
import { AppShell } from "@/shared/layout/AppShell";
import { ThemeProvider } from "@/shared/theme/ThemeProvider";

/**
 * Root component: the app shell (#52) around a placeholder home page. #54 replaces `devFixtureUser` with the user
 * from `/bff/user`, wires sign-in and sign-out to the BFF, and renders the routes in the shell.
 */
export function App() {
  const user = devFixtureUser;
  return (
    <AppProviders>
      <ThemeProvider>
        <AppShell
          user={user}
          currentPath={window.location.pathname}
          onSignOut={() => {
            toast.info("Sign-out arrives with the BFF session (#54).");
          }}
        >
          <HomePage user={user} />
        </AppShell>
      </ThemeProvider>
    </AppProviders>
  );
}
