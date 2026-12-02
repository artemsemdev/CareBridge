import { beforeEach, describe, expect, it, vi } from "vitest";
import {
  applyTheme,
  DARK_CLASS,
  isThemePreference,
  readStoredPreference,
  resolveTheme,
  storePreference,
  THEME_STORAGE_KEY,
} from "@/shared/theme/theme";

beforeEach(() => {
  localStorage.clear();
});

describe("readStoredPreference", () => {
  it("returns a stored preference", () => {
    localStorage.setItem(THEME_STORAGE_KEY, "dark");

    expect(readStoredPreference(localStorage)).toBe("dark");
  });

  it("ignores a missing or unknown value", () => {
    localStorage.removeItem(THEME_STORAGE_KEY);
    expect(readStoredPreference(localStorage)).toBeNull();

    localStorage.setItem(THEME_STORAGE_KEY, "sepia");
    expect(readStoredPreference(localStorage)).toBeNull();
  });

  it("returns null without storage or when reading it throws", () => {
    vi.spyOn(Storage.prototype, "getItem").mockImplementation(() => {
      throw new DOMException("Storage is disabled", "SecurityError");
    });

    expect(readStoredPreference(null)).toBeNull();
    expect(readStoredPreference(localStorage)).toBeNull();
  });
});

describe("storePreference", () => {
  it("stores the preference under the shared key", () => {
    storePreference(localStorage, "light");

    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe("light");
  });

  it("does not throw when the storage refuses", () => {
    vi.spyOn(Storage.prototype, "setItem").mockImplementation(() => {
      throw new DOMException("Quota exceeded", "QuotaExceededError");
    });

    expect(() => {
      storePreference(localStorage, "dark");
    }).not.toThrow();
    expect(() => {
      storePreference(null, "dark");
    }).not.toThrow();
  });
});

describe("resolveTheme", () => {
  it("follows the system only for the system preference", () => {
    expect(resolveTheme("system", true)).toBe("dark");
    expect(resolveTheme("system", false)).toBe("light");
    expect(resolveTheme("light", true)).toBe("light");
    expect(resolveTheme("dark", false)).toBe("dark");
  });
});

describe("applyTheme", () => {
  it("sets and removes the dark class", () => {
    const root = document.createElement("html");

    applyTheme("dark", root);
    expect(root).toHaveClass(DARK_CLASS);

    applyTheme("light", root);
    expect(root).not.toHaveClass(DARK_CLASS);
  });
});

describe("isThemePreference", () => {
  it("accepts the three preferences only", () => {
    expect(["light", "dark", "system"].every(isThemePreference)).toBe(true);
    expect(isThemePreference("auto")).toBe(false);
    expect(isThemePreference(null)).toBe(false);
  });
});
