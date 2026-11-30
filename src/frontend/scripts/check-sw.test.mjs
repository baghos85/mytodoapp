// Runs in the default jsdom environment (the shared setup file needs it); node:* modules work there too.
import { mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { afterEach, describe, expect, it } from 'vitest';
import { checkServiceWorker, findMissingSwLiterals } from './check-sw.mjs';

const SW_WITH_PLUGIN =
  'e.registerRoute(r,new e.NetworkFirst({cacheName:"api-v1",plugins:[{handlerWillStart:async({state:s})=>' +
  '{s&&(s.session=await caches.match("/__api-v1-session",{cacheName:"api-v1-session"}))}}]}),"GET");';
const SW_WITHOUT_PLUGIN =
  'e.registerRoute(r,new e.NetworkFirst({cacheName:"api-v1",plugins:[]}),"GET");';

/** @type {string[]} */
const tempDirs = [];

/** @param {string | undefined} sw */
function makeDist(sw) {
  const dist = mkdtempSync(path.join(tmpdir(), 'check-sw-'));
  tempDirs.push(dist);
  if (sw !== undefined) writeFileSync(path.join(dist, 'sw.js'), sw);
  return dist;
}

afterEach(() => {
  for (const dir of tempDirs.splice(0)) rmSync(dir, { recursive: true, force: true });
});

describe('check-sw', () => {
  it('checkServiceWorker_PluginInSw_ReturnsZero', () => {
    /** @type {string[]} */
    const lines = [];

    expect(checkServiceWorker(makeDist(SW_WITH_PLUGIN), (line) => lines.push(line))).toBe(0);
    expect(lines.join('\n')).toContain('contains the API cache session plugin');
  });

  it('checkServiceWorker_PluginMissing_ReturnsOneAndNamesMissingLiterals', () => {
    /** @type {string[]} */
    const lines = [];

    expect(checkServiceWorker(makeDist(SW_WITHOUT_PLUGIN), (line) => lines.push(line))).toBe(1);
    expect(lines.join('\n')).toContain('"api-v1-session"');
  });

  it('findMissingSwLiterals_NoSwJs_Throws', () => {
    expect(() => findMissingSwLiterals(makeDist(undefined))).toThrow(/sw\.js not found/);
  });
});
