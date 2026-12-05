#!/usr/bin/env node
// Exports the static images of one rendered Archify diagram for the README, the docs site and the case study (#101):
// PNG and WebP, light and dark theme, through the standalone Viewer's own raster export (the same code path as its
// Export menu; up to 4x, capped at 16 megapixels).
//
//   node scripts/diagrams/export-images.mjs docs/diagrams/<area>/<name>.<type>.html docs/images/<area>/<name>
//
// writes docs/images/<area>/<name>.png, <name>-dark.png, <name>.webp and <name>-dark.webp, replacing older copies.
// Needs the pinned Archify skill (scripts/ci/install-archify.sh) and Chrome or Chromium (ARCHIFY_CHROME selects the
// executable). Exports are not byte-reproducible across machines (fonts, Chrome version), so CI checks only that the
// exports the index in docs/diagrams/README.md links to exist (scripts/ci/verify-diagrams.sh).
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const skill = path.join(repoRoot, '.claude/skills/archify');
if (!fs.existsSync(path.join(skill, 'bin/visual-check.mjs'))) {
  console.error('The Archify skill is not installed; run scripts/ci/install-archify.sh first.');
  process.exit(2);
}
const { ChromeVisualBrowser, findChrome } = await import(pathToFileURL(path.join(skill, 'bin/visual-check.mjs')).href);
const { createOwnedTempDirectory } = await import(
  pathToFileURL(path.join(skill, 'renderers/shared/owned-temp-directory.mjs')).href
);

const variants = [
  { theme: 'light', format: 'png', suffix: '.png' },
  { theme: 'dark', format: 'png', suffix: '-dark.png' },
  { theme: 'light', format: 'webp', suffix: '.webp' },
  { theme: 'dark', format: 'webp', suffix: '-dark.webp' },
];
const signatures = {
  png: (bytes) => bytes.subarray(0, 8).equals(Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a])),
  webp: (bytes) => bytes.subarray(0, 4).toString('latin1') === 'RIFF' && bytes.subarray(8, 12).toString('latin1') === 'WEBP',
};

async function exportOne(browser, session, artifact, staging, { theme, format }) {
  const loaded = browser.cdp.waitFor('Page.loadEventFired', session);
  loaded.catch(() => {});
  const url = `${pathToFileURL(artifact).href}?theme=${theme}`;
  const navigation = await browser.cdp.send('Page.navigate', { url }, session);
  if (navigation.errorText) throw new Error(`Chrome navigation failed: ${navigation.errorText}`);
  await loaded;
  const ready = await browser.cdp.send('Runtime.evaluate', {
    expression: `(async () => {
      if (!window.Archify || !Archify.exportMenu || typeof Archify.exportMenu.run !== 'function') throw new Error('This HTML does not support Viewer export');
      if (document.fonts && document.fonts.ready) await document.fonts.ready;
      if (Archify.layoutStability && Archify.layoutStability.whenStable) await Archify.layoutStability.whenStable();
      return document.documentElement.getAttribute('data-theme');
    })()`,
    awaitPromise: true,
    returnByValue: true,
  }, session);
  if (ready.exceptionDetails) throw new Error(ready.exceptionDetails.exception?.description || ready.exceptionDetails.text);
  if (ready.result?.value !== theme) throw new Error(`The Viewer did not switch to the ${theme} theme`);

  const started = browser.cdp.waitFor('Browser.downloadWillBegin', undefined, 60000);
  started.catch(() => {});
  // A failed export opens an alert(); dismiss it so the page stays scriptable and the error attribute is read.
  browser.cdp.waitFor('Page.javascriptDialogOpening', session, 60000)
    .then(() => browser.cdp.send('Page.handleJavaScriptDialog', { accept: true }, session))
    .catch(() => {});
  // The Viewer records a finished export in data-last-export-format and a failure in data-last-export-error.
  const done = new Promise((resolve, reject) => {
    const poll = async () => {
      for (let attempt = 0; attempt < 1200; attempt++) {
        const exported = await browser.cdp.send('Runtime.evaluate', {
          expression: `[document.documentElement.getAttribute('data-last-export-format'), document.documentElement.getAttribute('data-last-export-error')]`,
          returnByValue: true,
        }, session);
        const [lastFormat, lastError] = exported.result?.value ?? [];
        if (lastError) return reject(new Error(`Viewer export failed: ${lastError}`));
        if (lastFormat === format) return resolve();
        await new Promise((r) => setTimeout(r, 50));
      }
      reject(new Error(`Viewer ${format} export timed out`));
    };
    poll().catch(reject);
  });
  const launched = await browser.cdp.send('Runtime.evaluate', {
    expression: `void Archify.exportMenu.run(${JSON.stringify(format)})`,
  }, session);
  if (launched.exceptionDetails) throw new Error(launched.exceptionDetails.exception?.description || launched.exceptionDetails.text);
  await done;
  const download = await started;
  const downloaded = path.join(staging, download.guid);
  let bytes;
  for (let attempt = 0; attempt < 1200; attempt++) {
    if (fs.existsSync(downloaded)) {
      bytes = fs.readFileSync(downloaded);
      // The download is complete once the file stops growing and has a valid image header.
      await new Promise((r) => setTimeout(r, 100));
      if (signatures[format](bytes) && fs.statSync(downloaded).size === bytes.length) break;
    } else {
      await new Promise((r) => setTimeout(r, 50));
    }
  }
  if (!bytes || !signatures[format](bytes)) throw new Error(`The Viewer did not finish downloading a valid ${format}`);
  return bytes;
}

async function main() {
  const [input, stem, ...extra] = process.argv.slice(2);
  if (!input || !stem || extra.length > 0 || path.extname(input).toLowerCase() !== '.html' || /\.(png|webp)$/i.test(stem)) {
    throw new Error('Usage: node scripts/diagrams/export-images.mjs <diagram.html> <output-stem without extension>');
  }
  const artifact = path.resolve(input);
  if (!fs.statSync(artifact).isFile()) throw new Error(`Not a file: ${input}`);
  const chrome = findChrome();
  if (!chrome) throw new Error('Chrome or Chromium not found; set ARCHIFY_CHROME to its executable');
  const target = path.resolve(stem);
  fs.mkdirSync(path.dirname(target), { recursive: true });
  const staging = createOwnedTempDirectory('archify-images-', { parent: path.dirname(target) });
  let browser;
  try {
    browser = new ChromeVisualBrowser(chrome);
    const session = await browser.sessionPromise;
    await browser.cdp.send('Browser.setDownloadBehavior', {
      behavior: 'allowAndName', downloadPath: staging.path, eventsEnabled: true,
    });
    for (const variant of variants) {
      const bytes = await exportOne(browser, session, artifact, staging.path, variant);
      const output = `${target}${variant.suffix}`;
      fs.writeFileSync(output, bytes);
      console.log(`Exported ${path.relative(process.cwd(), output)} (${variant.theme}, ${bytes.length} bytes)`);
    }
  } finally {
    try {
      if (browser) await browser.close();
    } finally {
      await staging.cleanup();
    }
  }
}

main().catch((error) => {
  console.error(error.message);
  process.exitCode = 1;
});
