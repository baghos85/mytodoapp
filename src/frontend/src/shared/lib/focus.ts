/**
 * Focuses the page `<h1>` in `#main-content` (falls back to `#main-content` itself). Used after a
 * client-side navigation and when the focused element disappeared (e.g. a deleted task's row), so
 * keyboard and screen reader users keep a sensible place (SPEC 7.3, WCAG 2.4.3).
 */
export function focusPageHeading(): void {
  const main = document.getElementById('main-content');
  const heading = main?.querySelector<HTMLElement>('h1');
  if (heading) {
    // Programmatic focus target only; not in the tab order.
    if (!heading.hasAttribute('tabindex')) heading.setAttribute('tabindex', '-1');
    heading.focus();
  } else {
    main?.focus();
  }
}
