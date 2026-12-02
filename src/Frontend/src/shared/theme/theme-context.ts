import { createContext, useContext } from "react";
import type { ResolvedTheme, ThemePreference } from "@/shared/theme/theme";

export interface ThemeContextValue {
  /** What the user chose: light, dark or follow the system. */
  preference: ThemePreference;
  /** The theme on screen. */
  resolvedTheme: ResolvedTheme;
  setPreference: (preference: ThemePreference) => void;
}

export const ThemeContext = createContext<ThemeContextValue | null>(null);

/** The current theme and a way to change it. Must be used inside a ThemeProvider. */
export function useTheme(): ThemeContextValue {
  const context = useContext(ThemeContext);
  if (context === null) {
    throw new Error("useTheme must be used inside a <ThemeProvider>.");
  }
  return context;
}
