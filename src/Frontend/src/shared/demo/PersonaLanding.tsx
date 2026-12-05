import { LoaderCircleIcon, LogInIcon } from "lucide-react";
import type { ReactNode } from "react";
import { initials } from "@/shared/lib/initials";
import type {
  DemoPersonaKey,
  DemoPersonaProfile,
} from "@/shared/demo/persona-profiles";
import { Avatar, AvatarFallback } from "@/shared/ui/avatar";
import { Button } from "@/shared/ui/button";
import {
  Card,
  CardContent,
  CardDescription,
  CardFooter,
  CardHeader,
  CardTitle,
} from "@/shared/ui/card";

interface PersonaLandingProps {
  /** The personas the BFF's one-click sign-in offers, in display order. */
  personas: readonly DemoPersonaProfile[];
  /** Signs the persona in with one click. */
  onSignIn: (persona: DemoPersonaKey) => void;
  /** The persona being signed in: its button shows the progress and every button waits. */
  pending?: DemoPersonaKey;
  /** Shown above the cards, for example a failed sign-in. */
  notice?: ReactNode;
  /** Starts the normal sign-in, with the identity provider's form. */
  onSignInWithPassword?: () => void;
}

/**
 * The signed-out landing page of a demo (#100): what CareBridge is, and one card per persona with its role, what it
 * does and what to try, and a button that signs it in with one click. The header's "Sign in" still opens the identity
 * provider's form.
 */
export function PersonaLanding({
  personas,
  onSignIn,
  pending,
  notice,
  onSignInWithPassword,
}: PersonaLandingProps) {
  const pendingProfile = personas.find((persona) => persona.key === pending);
  return (
    <div className="mx-auto flex w-full max-w-6xl flex-col gap-6">
      <div className="flex max-w-3xl flex-col gap-2">
        <h1 className="text-3xl font-semibold tracking-tight">
          Explore CareBridge
        </h1>
        <p className="text-muted-foreground">
          You are not signed in. CareBridge coordinates patients&apos; care
          after they leave hospital: care plans, remote readings and alerts,
          follow-up tasks, notifications and an audit trail. Pick a persona to
          sign in with one click; a short tour shows you around. Every patient,
          reading and person here is synthetic.
        </p>
      </div>
      {notice}
      <p role="status" className="sr-only">
        {pendingProfile === undefined
          ? ""
          : `Signing in as ${pendingProfile.name}…`}
      </p>
      <ul
        aria-label="Demo personas"
        className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4"
      >
        {personas.map((persona) => {
          const headingId = `persona-${persona.key}`;
          const isPending = persona.key === pending;
          return (
            <li key={persona.key} className="flex">
              <Card className="w-full">
                <CardHeader className="flex flex-row items-center gap-3">
                  <Avatar className="size-10" aria-hidden="true">
                    <AvatarFallback className="bg-primary text-sm text-primary-foreground">
                      {initials(persona.name)}
                    </AvatarFallback>
                  </Avatar>
                  <div className="flex flex-col gap-0.5">
                    <CardTitle>
                      <h2 id={headingId} className="text-base font-semibold">
                        {persona.name}
                      </h2>
                    </CardTitle>
                    <CardDescription>{persona.roleLabel}</CardDescription>
                  </div>
                </CardHeader>
                <CardContent className="flex flex-1 flex-col gap-3 text-sm">
                  <p>{persona.summary}</p>
                  <div className="flex flex-col gap-1">
                    <h3 className="font-medium">Try this</h3>
                    <ul className="list-disc space-y-1 pl-5 text-muted-foreground">
                      {persona.tryThis.map((step) => (
                        <li key={step}>{step}</li>
                      ))}
                    </ul>
                  </div>
                </CardContent>
                <CardFooter>
                  <Button
                    className="w-full"
                    disabled={pending !== undefined}
                    aria-busy={isPending}
                    onClick={() => {
                      onSignIn(persona.key);
                    }}
                  >
                    {isPending ? (
                      <LoaderCircleIcon
                        aria-hidden="true"
                        className="animate-spin motion-reduce:animate-none"
                      />
                    ) : (
                      <LogInIcon aria-hidden="true" />
                    )}
                    Sign in as {persona.name}
                  </Button>
                </CardFooter>
              </Card>
            </li>
          );
        })}
      </ul>
      {onSignInWithPassword !== undefined && (
        <p className="text-sm text-muted-foreground">
          Prefer the sign-in form?{" "}
          <Button
            variant="link"
            className="h-auto p-0 text-sm"
            onClick={onSignInWithPassword}
          >
            Sign in with a user name and password
          </Button>
        </p>
      )}
    </div>
  );
}
