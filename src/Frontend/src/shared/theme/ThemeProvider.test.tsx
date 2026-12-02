import { act, render, renderHook, screen } from "@testing-library/react";
import { userEvent } from "@testing-library/user-event";
import { beforeEach, describe, expect, it } from "vitest";
import { stubLayoutApis, stubMatchMedia } from "@/shared/testing/browser-apis";
import {
  DARK_CLASS,
  SYSTEM_DARK_QUERY,
  THEME_STORAGE_KEY,
} from "@/shared/theme/theme";
import { useTheme } from "@/shared/theme/theme-context";
import { ThemeProvider } from "@/shared/theme/ThemeProvider";
import { ThemeToggle } from "@/shared/theme/ThemeToggle";
import { axe } from "@/test";

const root = document.documentElement;
const prefersDark = (query: string) => query === SYSTEM_DARK_QUERY;

beforeEach(() => {
  localStorage.clear();
  root.classList.remove(DARK_CLASS);
  stubLayoutApis();
});

describe("ThemeProvider", () => {
  it("follows the system theme by default, including later changes", () => {
    const system = stubMatchMedia(() => false);
    const { result } = renderHook(() => useTheme(), {
      wrapper: ThemeProvider,
    });

    expect(result.current.preference).toBe("system");
    expect(result.current.resolvedTheme).toBe("light");
    expect(root).not.toHaveClass(DARK_CLASS);

    act(() => {
      system.setMatches(prefersDark);
    });

    expect(result.current.resolvedTheme).toBe("dark");
    expect(root).toHaveClass(DARK_CLASS);
  });

  it("starts from the stored preference", () => {
    stubMatchMedia(prefersDark);
    localStorage.setItem(THEME_STORAGE_KEY, "light");

    const { result } = renderHook(() => useTheme(), {
      wrapper: ThemeProvider,
    });

    expect(result.current.preference).toBe("light");
    expect(root).not.toHaveClass(DARK_CLASS);
  });

  it("keeps the preference in memory only without storage", () => {
    stubMatchMedia();
    const { result } = renderHook(() => useTheme(), {
      wrapper: ({ children }) => (
        <ThemeProvider storage={null} defaultPreference="dark">
          {children}
        </ThemeProvider>
      ),
    });

    expect(result.current.resolvedTheme).toBe("dark");

    act(() => {
      result.current.setPreference("light");
    });

    expect(result.current.resolvedTheme).toBe("light");
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBeNull();
  });

  it("works without matchMedia, as light", () => {
    const { result } = renderHook(() => useTheme(), {
      wrapper: ThemeProvider,
    });

    expect(result.current.resolvedTheme).toBe("light");
  });
});

describe("useTheme", () => {
  it("throws outside a ThemeProvider", () => {
    expect(() => renderHook(() => useTheme())).toThrow(
      "useTheme must be used inside a <ThemeProvider>.",
    );
  });
});

describe("ThemeToggle", () => {
  it("switches the theme and remembers the choice", async () => {
    stubMatchMedia();
    const user = userEvent.setup();
    render(
      <ThemeProvider>
        <ThemeToggle />
      </ThemeProvider>,
    );

    await user.click(screen.getByRole("button", { name: "Color theme" }));
    expect(screen.getByRole("menuitemradio", { name: "System" })).toBeChecked();
    await user.click(screen.getByRole("menuitemradio", { name: "Dark" }));

    expect(root).toHaveClass(DARK_CLASS);
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe("dark");
  });

  it("has no axe violations", async () => {
    stubMatchMedia();
    const { container } = render(
      <ThemeProvider>
        <ThemeToggle />
      </ThemeProvider>,
    );

    expect(await axe(container)).toHaveNoViolations();
  });
});
