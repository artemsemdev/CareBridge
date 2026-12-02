import { useEffect, useState, useSyncExternalStore } from "react";
import type { ReactNode } from "react";
import {
  applyTheme,
  readStoredPreference,
  resolveTheme,
  storePreference,
  SYSTEM_DARK_QUERY,
} from "@/shared/theme/theme";
import type { ThemePreference } from "@/shared/theme/theme";
import { ThemeContext } from "@/shared/theme/theme-context";

interface ThemeProviderProps {
  children: ReactNode;
  /**
   * Where the preference is kept between visits: `localStorage` by default. `null` keeps it in memory only, for
   * Storybook and tests, where the theme comes from the toolbar or the test.
   */
  storage?: Storage | null;
  /** The preference when none is stored: follow the system. */
  defaultPreference?: ThemePreference;
}

function subscribeToSystemTheme(onChange: () => void): () => void {
  if (typeof window.matchMedia !== "function") {
    return () => undefined;
  }
  const query = window.matchMedia(SYSTEM_DARK_QUERY);
  query.addEventListener("change", onChange);
  return () => {
    query.removeEventListener("change", onChange);
  };
}

/** `window.localStorage`, or null where reading it throws (storage blocked by the browser's privacy settings). */
function localStorageOrNull(): Storage | null {
  try {
    return window.localStorage;
  } catch {
    return null;
  }
}

function systemPrefersDark(): boolean {
  return (
    typeof window.matchMedia === "function" &&
    window.matchMedia(SYSTEM_DARK_QUERY).matches
  );
}

/**
 * Provides the color theme (`useTheme`) and keeps the `dark` class on <html> in step with it, including changes of
 * the system setting while the preference is "system". public/theme-init.js has already set the class before the
 * first paint, so this only changes it when the user or the system does.
 */
export function ThemeProvider({
  children,
  storage: storageProp,
  defaultPreference = "system",
}: ThemeProviderProps) {
  const storage =
    storageProp === undefined ? localStorageOrNull() : storageProp;
  const [preference, setPreferenceState] = useState<ThemePreference>(
    () => readStoredPreference(storage) ?? defaultPreference,
  );
  const prefersDark = useSyncExternalStore(
    subscribeToSystemTheme,
    systemPrefersDark,
  );
  const resolvedTheme = resolveTheme(preference, prefersDark);

  useEffect(() => {
    applyTheme(resolvedTheme, document.documentElement);
  }, [resolvedTheme]);

  function setPreference(next: ThemePreference) {
    setPreferenceState(next);
    storePreference(storage, next);
  }

  return (
    <ThemeContext value={{ preference, resolvedTheme, setPreference }}>
      {children}
    </ThemeContext>
  );
}
