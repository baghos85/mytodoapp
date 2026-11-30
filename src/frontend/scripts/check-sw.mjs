// Service worker build check (#66, ADR-028). Run after `npm run build` (part of `npm run check:bundle`).
//
// The API cache session plugin is written into dist/sw.js by Workbox from its source. Unit tests can't see
// whether a config change dropped it from the build, so this checks the built worker: it must contain the
// `api-v1` runtime cache and the plugin's marker cache literal. No dependencies: node:fs and node:path only.

import { existsSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

/** Literals the built service worker must contain (keep in sync with clearClientData.ts). */
export const REQUIRED_SW_LITERALS = ['"api-v1"', '"api-v1-session"', '"/__api-v1-session"'];

/**
 * Returns the required literals missing from dist/sw.js.
 * @param {string} distDir
 * @returns {string[]}
 */
export function findMissingSwLiterals(distDir) {
  const swPath = path.join(distDir, 'sw.js');
  if (!existsSync(swPath)) {
    throw new Error(`${swPath} not found. Run \`npm run build\` first.`);
  }
  const source = readFileSync(swPath, 'utf8');
  return REQUIRED_SW_LITERALS.filter((literal) => !source.includes(literal));
}

/**
 * Prints the result and returns the process exit code (0 when the plugin is in sw.js, 1 otherwise).
 * @param {string} distDir
 * @param {(line: string) => void} log
 */
export function checkServiceWorker(distDir, log = console.log) {
  const missing = findMissingSwLiterals(distDir);
  if (missing.length > 0) {
    log(
      `dist/sw.js lacks ${missing.join(', ')}: the API cache session plugin (ADR-028) is not in the ` +
        'built service worker. Check the `api-v1` runtimeCaching entry in vite.config.ts.',
    );
    return 1;
  }
  log('dist/sw.js contains the API cache session plugin (ADR-028).');
  return 0;
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
  const distDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', 'dist');
  try {
    process.exitCode = checkServiceWorker(distDir);
  } catch (error) {
    console.error(`check:sw failed: ${error instanceof Error ? error.message : String(error)}`);
    process.exitCode = 1;
  }
}
