import { readFileSync } from "node:fs";
import path from "node:path";

/** A top-level screen of the SPA: its navigation label and address. */
export interface Screen {
  label: string;
  href: string;
}

interface ExpectedNavigation {
  screens: Screen[];
  personas: Record<string, string[]>;
  landing: Record<string, string>;
}

// The expectations live in a JSON file so that the SPA's own unit tests can check them against navigation.ts and the
// role permissions without importing anything from here (src/Frontend/src/shared/layout/navigation.test.ts).
const expectedNavigation = JSON.parse(
  readFileSync(
    path.join(import.meta.dirname, "expected-navigation.json"),
    "utf8",
  ),
) as ExpectedNavigation;

/** The SPA's top-level screens, in navigation order. */
export const screens: readonly Screen[] = expectedNavigation.screens;

/** The screen with this navigation label. */
export function screen(label: string): Screen {
  const found = screens.find((candidate) => candidate.label === label);
  if (found === undefined) {
    throw new Error(
      `There is no screen "${label}" in support/expected-navigation.json.`,
    );
  }
  return found;
}

export type PersonaKey = "cora" | "drLee" | "omar" | "ava";

/** A synthetic demo persona of the CareBridge realm (ADR-018 §4, infra/keycloak/carebridge-realm.json). */
export interface Persona {
  key: PersonaKey;
  /** The Keycloak user name. */
  userName: string;
  /** The e-mail address: the sign-in name in Entra External ID (infra/entra/setup-entra.ps1 takes it from the realm). */
  email: string;
  /** The display name (`name` claim) the shell shows. */
  displayName: string;
  /** The role as the user menu describes it (src/Frontend/src/shared/auth/permissions.ts). */
  roleLabel: string;
  /** The Aspire parameter that holds the password (CareBridgeIdentityHostingExtensions.Personas). */
  passwordParameter: string;
  /** The environment variable the tests read the password from; the global setup sets it. */
  passwordVariable: string;
  /** The navigation labels the persona sees, in order (support/expected-navigation.json). */
  navigation: readonly string[];
  /**
   * The screen the persona lands on at `/`, so after signing in and from the Home link: Home, or the role's default
   * screen (the operations manager's dashboard, #87; `landingByRole` in the SPA's navigation.ts).
   */
  landing: Screen;
  /**
   * A screen the persona's role does not grant, which shows the 403 page, or `null` when the role grants every screen
   * (Omar, the operations manager, until a later milestone adds a screen his role lacks).
   */
  forbidden: Screen | null;
}

function persona(
  key: PersonaKey,
  userName: string,
  displayName: string,
  roleLabel: string,
  forbiddenScreen: string | null,
): Persona {
  const navigation = expectedNavigation.personas[userName];
  if (navigation === undefined) {
    throw new Error(
      `support/expected-navigation.json has no navigation for "${userName}".`,
    );
  }
  const landing = expectedNavigation.landing[userName];
  if (landing === undefined) {
    throw new Error(
      `support/expected-navigation.json has no landing screen for "${userName}".`,
    );
  }
  const variableSuffix = userName.replace(/\W/g, "_").toUpperCase();
  return {
    key,
    userName,
    email: `${userName}@example.com`,
    displayName,
    roleLabel,
    passwordParameter: `keycloak-${userName.replace(/\W/g, "-")}-password`,
    passwordVariable: `E2E_PASSWORD_${variableSuffix}`,
    navigation,
    landing: screen(landing),
    forbidden: forbiddenScreen === null ? null : screen(forbiddenScreen),
  };
}

/** The four personas. Each has one forbidden screen from a different part of the matrix, where the role has one. */
export const personas: Record<PersonaKey, Persona> = {
  cora: persona("cora", "cora", "Cora", "Care coordinator", "Audit log"),
  drLee: persona("drLee", "dr.lee", "Dr. Lee", "Clinician", "Configuration"),
  omar: persona("omar", "omar", "Omar", "Operations manager", null),
  ava: persona("ava", "ava", "Ava", "Auditor", "Cases"),
};

export const allPersonas: readonly Persona[] = Object.values(personas);

/** The screen the persona sees at the target's address: its landing screen for Home (`/`), the target otherwise. */
export function screenShown(target: Screen, persona: Persona): Screen {
  return target.href === "/" ? persona.landing : target;
}

/** The persona's password, from its environment variable (set by the global setup, or by hand for E2E_BASE_URL). */
export function passwordOf(persona: Persona): string {
  const password = process.env[persona.passwordVariable];
  if (password === undefined || password === "") {
    throw new Error(
      `${persona.passwordVariable} is not set. The global setup sets it when it starts the AppHost; with E2E_BASE_URL, ` +
        "set the four E2E_PASSWORD_* variables to the personas' passwords in that environment (README.md).",
    );
  }
  return password;
}

/** Where the setup project saves the persona's session (storage state); .auth/ is gitignored. */
export function storageStatePath(persona: Persona): string {
  return path.join(import.meta.dirname, "..", ".auth", `${persona.key}.json`);
}
