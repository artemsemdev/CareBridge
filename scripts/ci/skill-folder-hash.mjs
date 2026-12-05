#!/usr/bin/env node
// Prints the content hash of an installed agent skill folder, computed exactly like the `computedHash` that the
// `skills` CLI (https://github.com/vercel-labs/skills) records in skills-lock.json: SHA-256 over every file, sorted
// by its relative path (byte order), each written as `path \0 length \0 content`, CRLF line endings of text files
// normalized to LF, `metadata.json` files and `.git`, `__pycache__`, `__pypackages__` folders left out, symbolic
// links followed only when they stay inside the folder.
//
//   node scripts/ci/skill-folder-hash.mjs .claude/skills/archify
//
// Used by scripts/ci/install-archify.sh to verify the installed Archify skills against skills-lock.json (#101).
import { createHash } from 'node:crypto';
import { readdir, readFile, realpath, stat } from 'node:fs/promises';
import path from 'node:path';

const excludedFiles = new Set(['metadata.json']);
const excludedDirectories = new Set(['.git', '__pycache__', '__pypackages__']);

async function collect(directory, prefix, root, ancestors, results) {
  const real = await realpath(directory);
  if (ancestors.has(real)) return;
  const branch = new Set(ancestors).add(real);
  for (const entry of await readdir(directory, { withFileTypes: true })) {
    if (excludedFiles.has(entry.name)) continue;
    if (entry.isDirectory() && excludedDirectories.has(entry.name)) continue;
    const full = path.join(directory, entry.name);
    const relative = prefix + entry.name;
    let isDirectory = entry.isDirectory();
    if (entry.isSymbolicLink()) {
      const target = await realpath(full).catch(() => null);
      if (!target || (target !== root && !target.startsWith(root + path.sep))) continue;
      isDirectory = (await stat(target)).isDirectory();
      if (isDirectory && excludedDirectories.has(entry.name)) continue;
    } else if (!isDirectory && !entry.isFile()) {
      continue;
    }
    if (isDirectory) await collect(full, `${relative}/`, root, branch, results);
    else results.push({ path: relative, content: await readFile(full) });
  }
}

function normalizeLineEndings(content) {
  if (content.includes(0) || !content.includes('\r\n')) return content;
  return Buffer.from(content.toString('latin1').replaceAll('\r\n', '\n'), 'latin1');
}

async function folderHash(directory) {
  const root = await realpath(directory);
  const files = [];
  await collect(directory, '', root, new Set(), files);
  const entries = files.map((file) => ({
    path: Buffer.from(file.path.split('\\').join('/'), 'utf-8'),
    content: normalizeLineEndings(file.content),
  }));
  entries.sort((a, b) => Buffer.compare(a.path, b.path));
  const hash = createHash('sha256');
  for (const { path: name, content } of entries) {
    hash.update(name);
    hash.update('\0');
    hash.update(String(content.length));
    hash.update('\0');
    hash.update(content);
  }
  return hash.digest('hex');
}

const [directory, ...extra] = process.argv.slice(2);
if (!directory || extra.length > 0) {
  console.error('Usage: node scripts/ci/skill-folder-hash.mjs <skill-folder>');
  process.exit(2);
}
console.log(await folderHash(directory));
