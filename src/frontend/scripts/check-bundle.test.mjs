// Runs in the default jsdom environment (the shared setup file needs it); node:* modules work there too.
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { gzipSync } from 'node:zlib';
import { afterEach, describe, expect, it } from 'vitest';
import {
  INITIAL_JS_BUDGET_BYTES,
  checkBundle,
  findInitialScripts,
  measureInitialJs,
} from './check-bundle.mjs';

const ENTRY = 'console.log("entry");'.repeat(50);
const PRELOAD = 'export const shared = 1;'.repeat(20);
const LAZY = 'export const page = 2;'.repeat(500);

const INDEX_HTML = `<!doctype html>
<html><head>
  <script type="module" crossorigin src="/assets/index-abc.js"></script>
  <link rel="modulepreload" crossorigin href="/assets/vendor-def.js">
  <link rel="stylesheet" crossorigin href="/assets/index-abc.css">
  <link rel="manifest" href="/manifest.webmanifest">
</head><body><div id="root"></div></body></html>`;

/** @type {string[]} */
const tempDirs = [];

function makeDist(html = INDEX_HTML) {
  const dist = mkdtempSync(path.join(tmpdir(), 'check-bundle-'));
  tempDirs.push(dist);
  mkdirSync(path.join(dist, 'assets'));
  writeFileSync(path.join(dist, 'index.html'), html);
  writeFileSync(path.join(dist, 'assets', 'index-abc.js'), ENTRY);
  writeFileSync(path.join(dist, 'assets', 'vendor-def.js'), PRELOAD);
  writeFileSync(path.join(dist, 'assets', 'LazyPage-xyz.js'), LAZY);
  writeFileSync(path.join(dist, 'assets', 'index-abc.css'), 'body{}');
  return dist;
}

const gzipBytes = (/** @type {string} */ text) => gzipSync(Buffer.from(text), { level: 9 }).length;

afterEach(() => {
  for (const dir of tempDirs.splice(0)) rmSync(dir, { recursive: true, force: true });
});

describe('findInitialScripts', () => {
  it('findInitialScripts_ViteIndexHtml_ReturnsEntryAndModulepreloadOnly', () => {
    expect(findInitialScripts(INDEX_HTML)).toEqual([
      '/assets/index-abc.js',
      '/assets/vendor-def.js',
    ]);
  });

  it('findInitialScripts_DuplicateReferences_ReturnsEachUrlOnce', () => {
    const html = `<script type="module" src="/a.js"></script><link rel='modulepreload' href='/a.js'>`;
    expect(findInitialScripts(html)).toEqual(['/a.js']);
  });
});

describe('measureInitialJs', () => {
  it('measureInitialJs_Build_SumsGzipSizesOfInitialFilesAndIgnoresLazyChunks', () => {
    const result = measureInitialJs(makeDist());

    expect(result.files.map((file) => file.url)).toEqual([
      '/assets/index-abc.js',
      '/assets/vendor-def.js',
    ]);
    expect(result.files[0].rawBytes).toBe(ENTRY.length);
    expect(result.totalGzipBytes).toBe(gzipBytes(ENTRY) + gzipBytes(PRELOAD));
  });

  it('measureInitialJs_NoScriptInIndexHtml_Throws', () => {
    expect(() => measureInitialJs(makeDist('<html><body></body></html>'))).toThrow(/no JS file/);
  });

  it('measureInitialJs_ReferencedFileMissing_Throws', () => {
    const html = '<script type="module" src="/assets/missing.js"></script>';
    expect(() => measureInitialJs(makeDist(html))).toThrow(/missing\.js/);
  });

  it('measureInitialJs_NoBuild_ThrowsAskingForBuild', () => {
    const dist = makeDist();
    rmSync(path.join(dist, 'index.html'));
    expect(() => measureInitialJs(dist)).toThrow(/npm run build/);
  });
});

describe('checkBundle', () => {
  it('checkBundle_Budget_Is200KbFromSpec', () => {
    expect(INITIAL_JS_BUDGET_BYTES).toBe(200 * 1024);
  });

  it('checkBundle_WithinBudget_ReturnsZeroAndPrintsTotal', () => {
    /** @type {string[]} */
    const lines = [];
    const code = checkBundle(makeDist(), INITIAL_JS_BUDGET_BYTES, (line) => lines.push(line));

    expect(code).toBe(0);
    expect(lines.join('\n')).toMatch(/Total/);
    expect(lines.join('\n')).toMatch(/within budget/);
  });

  it('checkBundle_OverBudget_ReturnsOneAndNamesBudgetAndActualSize', () => {
    /** @type {string[]} */
    const lines = [];
    const total = gzipBytes(ENTRY) + gzipBytes(PRELOAD);
    const code = checkBundle(makeDist(), total - 1, (line) => lines.push(line));

    expect(code).toBe(1);
    const message = lines.at(-1) ?? '';
    expect(message).toContain('over budget');
    expect(message).toContain(`${(total / 1024).toFixed(2)} KB`);
    expect(message).toContain(`${((total - 1) / 1024).toFixed(2)} KB`);
  });
});
