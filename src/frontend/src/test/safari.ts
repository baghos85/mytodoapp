import { onTestFinished } from 'vitest';

/**
 * Until the test ends, pressing a button gives it no focus, as in Safari (#88): focus goes to the nearest
 * ancestor with a `tabindex` (e.g. `<main>`) or is lost. In a modal dialog it never goes to the page
 * behind, which is inert.
 */
export function pressLikeSafari(): void {
  const onMouseDown = (event: MouseEvent) => {
    const button = event.target instanceof Element ? event.target.closest('button') : null;
    if (!button) return;
    event.preventDefault();
    const ancestor = button.parentElement?.closest<HTMLElement>('[tabindex], dialog');
    if (ancestor?.hasAttribute('tabindex')) ancestor.focus();
    else if (document.activeElement instanceof HTMLElement) document.activeElement.blur();
  };
  document.addEventListener('mousedown', onMouseDown, true);
  onTestFinished(() => document.removeEventListener('mousedown', onMouseDown, true));
}
