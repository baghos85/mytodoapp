import '@testing-library/jest-dom/vitest';
import { onlineManager } from '@tanstack/react-query';
import { cleanup, configure } from '@testing-library/react';
import { afterEach, beforeEach } from 'vitest';
import { reportNetworkSuccess } from '../shared/lib/connectivity';
import { setViewportWidth, viewports } from './viewport';

// Pages are lazy route modules: on a cold cache (first run after `npm ci`) loading one can exceed the
// default 1 s of `findBy*` / `waitFor`. Waits end as soon as the condition holds, so passing tests
// are not slower; only a real failure takes longer to report.
configure({ asyncUtilTimeout: 5_000 });

// jsdom has no modal <dialog> API. Minimal stand-in: toggles `open`, fires `cancel` then closes on Esc,
// and fires `close`, like a browser.
if (typeof HTMLDialogElement.prototype.showModal !== 'function') {
  const withEscape = new WeakSet<HTMLDialogElement>();
  HTMLDialogElement.prototype.showModal = function showModal(this: HTMLDialogElement) {
    this.open = true;
    // Like a browser: focus the first focusable element inside the dialog.
    this.querySelector<HTMLElement>(
      '[autofocus], button, [href], input, select, textarea, [tabindex]:not([tabindex="-1"])',
    )?.focus();
    if (!withEscape.has(this)) {
      withEscape.add(this);
      this.addEventListener('keydown', (event) => {
        // Like a browser, only the topmost (innermost) dialog closes, also when keydown bubbles up.
        const innermost = event.target instanceof Element ? event.target.closest('dialog') : null;
        if (event.key !== 'Escape' || !this.open || innermost !== this) return;
        // Like a browser: a cancelable `cancel` first; the dialog closes unless it was prevented.
        if (this.dispatchEvent(new Event('cancel', { cancelable: true }))) this.close();
      });
    }
  };
  HTMLDialogElement.prototype.close = function close(this: HTMLDialogElement) {
    if (!this.open) return;
    this.open = false;
    this.dispatchEvent(new Event('close'));
  };
}

beforeEach(() => {
  setViewportWidth(viewports.desktop);
});

afterEach(() => {
  cleanup();
  // Connectivity is module state: reset it so tests stay independent. TanStack's onlineManager also
  // follows the window `offline` event and would keep queries paused in the next test.
  reportNetworkSuccess();
  onlineManager.setOnline(true);
});
