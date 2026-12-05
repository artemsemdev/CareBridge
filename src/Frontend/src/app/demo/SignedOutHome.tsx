import { useMutation, useQuery } from "@tanstack/react-query";
import { useLocation } from "@tanstack/react-router";
import { useEffect } from "react";
import { HomePage } from "@/app/HomePage";
import { returnUrlOf } from "@/app/routing/guards";
import { toErrorNotice } from "@/shared/api";
import { redirectToLogin } from "@/shared/auth/session";
import {
  demoPersonasQueryOptions,
  signInAsDemoPersona,
} from "@/shared/demo/demo-api";
import {
  clearPendingPersona,
  pendingPersona,
} from "@/shared/demo/demo-session";
import { PersonaLanding } from "@/shared/demo/PersonaLanding";
import { profilesFor } from "@/shared/demo/persona-profiles";
import type { DemoPersonaKey } from "@/shared/demo/persona-profiles";
import { Alert, AlertDescription, AlertTitle } from "@/shared/ui/alert";

/**
 * `/` for a signed-out visitor. With the BFF's demo sign-in on (#100), the persona landing page: one card per persona,
 * each signing it in with one click, and the second half of the persona switcher (the persona it asked for is signed
 * in as soon as the sign-out has come back here). Without it, the signed-out home page with its "Sign in" button.
 */
export function SignedOutHome() {
  const personas = useQuery(demoPersonasQueryOptions());
  const location = useLocation();
  const signIn = useMutation({
    mutationFn: (persona: DemoPersonaKey) => signInAsDemoPersona(persona),
  });
  const { mutate } = signIn;
  const profiles = profilesFor(personas.data ?? []);

  // The persona switcher (#100): the user picked another persona, was signed out, and is back here.
  const offered = personas.data;
  useEffect(() => {
    if (offered === undefined) {
      return;
    }
    const wanted = pendingPersona();
    clearPendingPersona();
    const persona = offered.find((key) => key === wanted);
    if (persona !== undefined) {
      mutate(persona);
    }
  }, [offered, mutate]);

  if (personas.isPending) {
    return null;
  }
  if (profiles.length === 0) {
    return <HomePage user={null} />;
  }

  const failed = signIn.isError
    ? profiles.find((profile) => profile.key === signIn.variables)
    : undefined;
  const notice = signIn.isError ? toErrorNotice(signIn.error) : undefined;
  return (
    <PersonaLanding
      personas={profiles}
      pending={signIn.isPending ? signIn.variables : undefined}
      onSignIn={(persona) => {
        mutate(persona);
      }}
      onSignInWithPassword={() => {
        redirectToLogin(returnUrlOf(location));
      }}
      notice={
        notice !== undefined && (
          <Alert variant="destructive" className="max-w-3xl">
            <AlertTitle>
              {failed === undefined
                ? "The sign-in did not work"
                : `${failed.name} could not be signed in`}
            </AlertTitle>
            <AlertDescription>
              {notice.description ?? notice.title} Try again, or use the sign-in
              form.
            </AlertDescription>
          </Alert>
        )
      }
    />
  );
}
