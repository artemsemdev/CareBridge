/// <reference types="node" />
import { readFileSync } from "node:fs";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { stubMatchMedia } from "@/shared/testing/browser-apis";
import {
  DARK_CLASS,
  SYSTEM_DARK_QUERY,
  THEME_STORAGE_KEY,
} from "@/shared/theme/theme";

// public/theme-init.js runs before the app, outside the build, so it cannot import theme.ts: these tests run the file
// as the browser does and check that it agrees with theme.ts. Paths are relative to the Vitest root (src/Frontend).
const script = readFileSync("public/theme-init.js", "utf8");
const indexHtml = readFileSync("index.html", "utf8");

/** Runs public/theme-init.js in the test's window, as a classic script. */
function runThemeInit() {
  // eslint-disable-next-line @typescript-eslint/no-implied-eval -- the file under test is plain JavaScript, run as is.
  const run = new Function(script) as () => void;
  run();
}

const root = document.documentElement;

beforeEach(() => {
  localStorage.clear();
  root.classList.remove(DARK_CLASS);
});

describe("public/theme-init.js", () => {
  it("uses the storage key, class and media query of theme.ts", () => {
    expect(script).toContain(`"${THEME_STORAGE_KEY}"`);
    expect(script).toContain(`"${DARK_CLASS}"`);
    expect(script).toContain(`"${SYSTEM_DARK_QUERY}"`);
  });

  it("applies a stored dark preference", () => {
    stubMatchMedia(() => false);
    localStorage.setItem(THEME_STORAGE_KEY, "dark");

    runThemeInit();

    expect(root).toHaveClass(DARK_CLASS);
  });

  it("keeps a stored light preference on a dark system", () => {
    stubMatchMedia((query) => query === SYSTEM_DARK_QUERY);
    localStorage.setItem(THEME_STORAGE_KEY, "light");
    root.classList.add(DARK_CLASS);

    runThemeInit();

    expect(root).not.toHaveClass(DARK_CLASS);
  });

  it("follows the system without a stored preference", () => {
    stubMatchMedia((query) => query === SYSTEM_DARK_QUERY);

    runThemeInit();

    expect(root).toHaveClass(DARK_CLASS);
  });

  it("follows the system when storage is blocked", () => {
    stubMatchMedia((query) => query === SYSTEM_DARK_QUERY);
    vi.spyOn(Storage.prototype, "getItem").mockImplementation(() => {
      throw new DOMException("Storage is disabled", "SecurityError");
    });

    runThemeInit();

    expect(root).toHaveClass(DARK_CLASS);
  });
});

describe("index.html", () => {
  const document_ = new DOMParser().parseFromString(indexHtml, "text/html");

  it("loads theme-init.js as a classic script in <head>, before the first paint", () => {
    const script = document_.head.querySelector('script[src="/theme-init.js"]');

    expect(script).not.toBeNull();
    // Classic and render-blocking: no module type, no async, no defer.
    expect(script?.getAttribute("type")).toBeNull();
    expect(script?.hasAttribute("async")).toBe(false);
    expect(script?.hasAttribute("defer")).toBe(false);
  });

  it("has no inline script, so the Content Security Policy can forbid them", () => {
    const scripts = [...document_.querySelectorAll("script")];

    expect(scripts.length).toBeGreaterThan(0);
    for (const script of scripts) {
      expect(script.getAttribute("src")).toBeTruthy();
      expect(script.textContent.trim()).toBe("");
    }
  });
});
