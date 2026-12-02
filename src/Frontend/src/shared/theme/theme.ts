/**
 * The color theme: the user's preference (light, dark or follow the system) and the theme it resolves to.
 *
 * public/theme-init.js applies the stored preference before the first paint, without React; ThemeProvider takes over
 * once the app runs. Both use the storage key and values below; src/shared/theme/theme-init.test.ts checks that they
 * agree.
 */

export type ThemePreference = "light" | "dark" | "system";
export type ResolvedTheme = "light" | "dark";

export const themePreferences: readonly ThemePreference[] = [
  "light",
  "dark",
  "system",
];

/** The localStorage key of the preference. Keep in sync with public/theme-init.js. */
export const THEME_STORAGE_KEY = "carebridge-theme";

/** The class on <html> that switches the design tokens to the dark theme (src/app/index.css). */
export const DARK_CLASS = "dark";

export const SYSTEM_DARK_QUERY = "(prefers-color-scheme: dark)";

export function isThemePreference(value: unknown): value is ThemePreference {
  return themePreferences.includes(value as ThemePreference);
}

/** Reads the stored preference; anything missing, unknown or unreadable (storage disabled) counts as "system". */
export function readStoredPreference(
  storage: Storage | null,
): ThemePreference | null {
  try {
    const value = storage?.getItem(THEME_STORAGE_KEY);
    return isThemePreference(value) ? value : null;
  } catch {
    return null;
  }
}

/** Stores the preference; a storage that refuses (private mode, quota) keeps it for this page only. */
export function storePreference(
  storage: Storage | null,
  preference: ThemePreference,
): void {
  try {
    storage?.setItem(THEME_STORAGE_KEY, preference);
  } catch {
    // The preference still applies until the page is reloaded.
  }
}

export function resolveTheme(
  preference: ThemePreference,
  systemPrefersDark: boolean,
): ResolvedTheme {
  if (preference === "system") {
    return systemPrefersDark ? "dark" : "light";
  }
  return preference;
}

/** Sets or removes the dark class on the root element (<html>). */
export function applyTheme(theme: ResolvedTheme, root: HTMLElement): void {
  root.classList.toggle(DARK_CLASS, theme === "dark");
}
