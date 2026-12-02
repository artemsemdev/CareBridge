// Applies the stored color theme before the first paint, so a page in dark mode never flashes light (#52).
//
// index.html loads this file with a classic, render-blocking <script src> in <head>: it runs before the body is
// parsed. It is a file rather than an inline <script> so that the BFF's Content Security Policy can forbid inline
// scripts (script-src 'self', no 'unsafe-inline', no hash to maintain). It is served as is from public/, without a
// build step, so it is plain JavaScript and must not import anything.
//
// Keep it in step with src/shared/theme/theme.ts (storage key, values, class); src/shared/theme/theme-init.test.ts
// runs this file against it. After the app starts, ThemeProvider takes over.
(() => {
  const storageKey = "carebridge-theme";
  let preference = null;
  try {
    preference = window.localStorage.getItem(storageKey);
  } catch {
    // Storage is blocked: follow the system.
  }
  const dark =
    preference === "dark" ||
    (preference !== "light" &&
      typeof window.matchMedia === "function" &&
      window.matchMedia("(prefers-color-scheme: dark)").matches);
  document.documentElement.classList.toggle("dark", dark);
})();
