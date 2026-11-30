// Initial JS bundle budget check (SPEC 7.4, issue #61). Run after `npm run build`:
//   npm run check:bundle
//
// "Initial JS" is what the browser downloads before the first page can render: the JS files that
// dist/index.html references directly, i.e. every external <script src> (Vite emits one
// `<script type="module">` entry chunk) plus every `<link rel="modulepreload">` (chunks Vite
// statically imports from the entry; none today, but they would be fetched at start-up too).
// Lazy route chunks (React.lazy / dynamic import()), the service worker (sw.js, workbox-*.js) and
// CSS are not referenced from index.html and don't count.
//
// Sizes are gzip level 9 (as Vite's build report shows them); KB means 1024 bytes.
// No dependencies: node:fs, node:path and node:zlib only.

import { existsSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { gzipSync } from 'node:zlib';

/** SPEC 7.4: initial JS bundle <= 200 KB gzipped. Single source of truth for the CI check. */
export const INITIAL_JS_BUDGET_BYTES = 200 * 1024;

const TAG = /<(script|link)\b([^>]*)>/gi;
const ATTRIBUTE = /([^\s=/]+)(?:\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s"'>]+)))?/g;

/** @param {string} source */
function parseAttributes(source) {
  /** @type {Map<string, string>} */
  const attributes = new Map();
  for (const match of source.matchAll(ATTRIBUTE)) {
    attributes.set(match[1].toLowerCase(), match[2] ?? match[3] ?? match[4] ?? '');
  }
  return attributes;
}

/**
 * The JS URLs index.html makes the browser load at start-up, in document order, without duplicates.
 * @param {string} html
 * @returns {string[]}
 */
export function findInitialScripts(html) {
  /** @type {string[]} */
  const urls = [];
  for (const [, tag, attributeSource] of html.matchAll(TAG)) {
    const attributes = parseAttributes(attributeSource);
    let url;
    if (tag.toLowerCase() === 'script') {
      url = attributes.get('src');
    } else {
      const rel = (attributes.get('rel') ?? '').toLowerCase().split(/\s+/);
      if (rel.includes('modulepreload')) url = attributes.get('href');
    }
    if (url && !urls.includes(url)) urls.push(url);
  }
  return urls;
}

/**
 * Maps a URL from index.html to a file in dist. Only same-origin paths are supported (Vite `base: '/'`).
 * @param {string} distDir
 * @param {string} url
 */
function resolveInDist(distDir, url) {
  if (/^([a-z][a-z\d+.-]*:)?\/\//i.test(url)) {
    throw new Error(
      `index.html loads a script from another origin (${url}); it can't be measured.`,
    );
  }
  const pathname = url.split(/[?#]/)[0].replace(/^\.?\//, '');
  return path.join(distDir, ...pathname.split('/'));
}

/**
 * Measures the initial JS of a Vite build.
 * @param {string} distDir
 * @returns {{ files: { url: string, rawBytes: number, gzipBytes: number }[], totalGzipBytes: number }}
 */
export function measureInitialJs(distDir) {
  const indexPath = path.join(distDir, 'index.html');
  if (!existsSync(indexPath)) {
    throw new Error(`${indexPath} not found. Run \`npm run build\` first.`);
  }
  const urls = findInitialScripts(readFileSync(indexPath, 'utf8'));
  if (urls.length === 0) {
    throw new Error(
      'index.html references no JS file; the build output is not what this check expects.',
    );
  }
  const files = urls.map((url) => {
    const filePath = resolveInDist(distDir, url);
    if (!existsSync(filePath))
      throw new Error(`index.html references ${url}, but ${filePath} does not exist.`);
    const content = readFileSync(filePath);
    return { url, rawBytes: content.length, gzipBytes: gzipSync(content, { level: 9 }).length };
  });
  return { files, totalGzipBytes: files.reduce((sum, file) => sum + file.gzipBytes, 0) };
}

/** @param {number} bytes */
export function formatKb(bytes) {
  return `${(bytes / 1024).toFixed(2)} KB`;
}

/**
 * Prints the report and returns the process exit code (0 within budget, 1 over budget).
 * @param {string} distDir
 * @param {number} budgetBytes
 * @param {(line: string) => void} log
 */
export function checkBundle(distDir, budgetBytes = INITIAL_JS_BUDGET_BYTES, log = console.log) {
  const { files, totalGzipBytes } = measureInitialJs(distDir);
  const width = Math.max(...files.map((file) => file.url.length), 'Total'.length);
  log('Initial JS (loaded by index.html), gzip level 9, 1 KB = 1024 bytes:');
  for (const file of files) {
    log(
      `  ${file.url.padEnd(width)}  ${formatKb(file.rawBytes).padStart(12)} raw  ${formatKb(file.gzipBytes).padStart(12)} gzip`,
    );
  }
  log(
    `  ${'Total'.padEnd(width)}  ${''.padStart(16)}  ${formatKb(totalGzipBytes).padStart(12)} gzip`,
  );
  const usage = `${formatKb(totalGzipBytes)} of ${formatKb(budgetBytes)} (${((totalGzipBytes / budgetBytes) * 100).toFixed(1)}%)`;
  if (totalGzipBytes > budgetBytes) {
    log(
      `Initial JS bundle is over budget: ${formatKb(totalGzipBytes)} gzipped > ${formatKb(budgetBytes)} (SPEC 7.4). ` +
        'Split code out of the entry chunk (route-level lazy loading) or drop a dependency.',
    );
    return 1;
  }
  log(`Initial JS bundle within budget: ${usage} (SPEC 7.4).`);
  return 0;
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
  const distDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', 'dist');
  try {
    process.exitCode = checkBundle(distDir);
  } catch (error) {
    console.error(`check:bundle failed: ${error instanceof Error ? error.message : String(error)}`);
    process.exitCode = 1;
  }
}
