import { act, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it } from 'vitest';
import { meHandler, stubFetch, testUser } from '../../test/fetchStub';
import { renderRoute } from '../../test/renderWithProviders';
import { pressLikeSafari } from '../../test/safari';
import { setViewportWidth, viewports } from '../../test/viewport';

/** Sidebar (desktop, tablet drawer): the views; the lists follow in their own section (Sidebar.test.tsx). */
const SIDEBAR_LINKS = [
  ['Today', '/today'],
  ['Upcoming', '/upcoming'],
  ['Completed', '/completed'],
] as const;

/** Mobile bottom navigation: the views and `/lists`. */
const BOTTOM_NAV_LINKS = [...SIDEBAR_LINKS, ['Lists', '/lists']] as const;

// Only `me` is stubbed here, so the Today count (Sidebar.test.tsx) never loads: the name is just "Today".
function expectMainNavLinks(nav: HTMLElement, expected: readonly (readonly [string, string])[]) {
  const links = within(nav).getAllByRole('link');
  expect(links.map((link) => [link.textContent, link.getAttribute('href')])).toEqual(expected);
}

async function renderToday() {
  const result = renderRoute('/today');
  await screen.findByRole('heading', { level: 1, name: 'Today' });
  return result;
}

describe('AppShell', () => {
  beforeEach(() => {
    stubFetch({ 'GET /auth/me': meHandler() });
  });

  it('AppShell_Desktop_ShowsSidebarNavigationAndPrivacyLink', async () => {
    setViewportWidth(viewports.desktop);
    await renderToday();

    expectMainNavLinks(screen.getByRole('navigation', { name: 'Main' }), SIDEBAR_LINKS);
    expect(screen.getByRole('link', { name: 'Today' })).toHaveAttribute('aria-current', 'page');
    expect(screen.getByRole('navigation', { name: 'Lists' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Privacy' })).toHaveAttribute('href', '/privacy');
    expect(screen.queryByRole('button', { name: 'Open navigation' })).not.toBeInTheDocument();
    expect(screen.queryByRole('banner')).not.toBeInTheDocument();
    expect(screen.getByRole('main')).toBeInTheDocument();
  });

  it('AppShell_Tablet_ShowsNavigationInDrawerBehindMenuButton', async () => {
    setViewportWidth(viewports.tablet);
    const { user, router } = await renderToday();

    const menuButton = screen.getByRole('button', { name: 'Open navigation' });
    expect(menuButton).toHaveAttribute('aria-expanded', 'false');
    expect(screen.queryByRole('navigation', { name: 'Main' })).not.toBeInTheDocument();

    await user.click(menuButton);

    const drawer = screen.getByRole('dialog', { name: 'Menu' });
    expect(menuButton).toHaveAttribute('aria-expanded', 'true');
    expectMainNavLinks(within(drawer).getByRole('navigation', { name: 'Main' }), SIDEBAR_LINKS);
    expect(within(drawer).getByRole('navigation', { name: 'Lists' })).toBeInTheDocument();
    expect(within(drawer).getByRole('link', { name: 'Privacy' })).toBeInTheDocument();

    await user.click(within(drawer).getByRole('link', { name: 'Upcoming' }));

    expect(await screen.findByRole('heading', { level: 1, name: 'Upcoming' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/upcoming');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('AppShell_DrawerClosedInSafari_ReturnsFocusToMenuButton', async () => {
    pressLikeSafari();
    setViewportWidth(viewports.tablet);
    const { user } = await renderToday();
    const menuButton = screen.getByRole('button', { name: 'Open navigation' });

    await user.click(menuButton);
    await user.keyboard('{Escape}');

    expect(menuButton).toHaveFocus();
  });

  it('AppShell_ViewportGrowsToDesktopWithDrawerOpen_DrawerStaysClosedBackAtTablet', async () => {
    setViewportWidth(viewports.tablet);
    const { user } = await renderToday();
    await user.click(screen.getByRole('button', { name: 'Open navigation' }));
    expect(screen.getByRole('dialog', { name: 'Menu' })).toBeInTheDocument();

    act(() => setViewportWidth(viewports.desktop));

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(screen.getByRole('navigation', { name: 'Main' })).toBeInTheDocument();

    act(() => setViewportWidth(viewports.tablet));

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Open navigation' })).toHaveAttribute(
      'aria-expanded',
      'false',
    );
  });

  it('AppShell_ClientSideNavigation_MovesFocusToPageHeading', async () => {
    const { user } = await renderToday();
    // First load: focus is not moved.
    expect(document.body).toHaveFocus();

    await user.click(screen.getByRole('link', { name: 'Completed' }));

    const heading = await screen.findByRole('heading', { level: 1, name: 'Completed' });
    await waitFor(() => expect(heading).toHaveFocus());
  });

  it('AppShell_NavigationFromDrawer_MovesFocusToPageHeading', async () => {
    setViewportWidth(viewports.tablet);
    const { user } = await renderToday();
    await user.click(screen.getByRole('button', { name: 'Open navigation' }));

    await user.click(
      within(screen.getByRole('dialog', { name: 'Menu' })).getByRole('link', { name: 'Completed' }),
    );

    const heading = await screen.findByRole('heading', { level: 1, name: 'Completed' });
    await waitFor(() => expect(heading).toHaveFocus());
  });

  it('AppShell_Mobile_ShowsTopBarWithTitleAndBottomNavigation', async () => {
    setViewportWidth(viewports.mobile);
    await renderToday();

    const banner = screen.getByRole('banner');
    expect(within(banner).getByText('Today')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Open navigation' })).not.toBeInTheDocument();
    expectMainNavLinks(screen.getByRole('navigation', { name: 'Main' }), BOTTOM_NAV_LINKS);
    expect(screen.queryByRole('link', { name: 'Privacy' })).not.toBeInTheDocument();
  });

  it('AppShell_AnyBreakpoint_HasSkipLinkToMain', async () => {
    await renderToday();

    expect(screen.getByRole('link', { name: 'Skip to main content' })).toHaveAttribute(
      'href',
      '#main-content',
    );
    expect(screen.getByRole('main')).toHaveAttribute('id', 'main-content');
  });

  it('AppShell_Desktop_SidebarShowsAccountEmailAccountLinkAndSignOut', async () => {
    setViewportWidth(viewports.desktop);
    await renderToday();

    const account = screen.getByRole('region', { name: 'Account' });
    expect(within(account).getByText(testUser.email)).toBeInTheDocument();
    expect(within(account).getByRole('link', { name: 'Account' })).toHaveAttribute(
      'href',
      '/account',
    );
    expect(within(account).getByRole('button', { name: 'Sign out' })).toBeEnabled();
  });

  it('AppShell_Tablet_DrawerContainsAccountSection', async () => {
    setViewportWidth(viewports.tablet);
    const { user } = await renderToday();

    await user.click(screen.getByRole('button', { name: 'Open navigation' }));

    const drawer = screen.getByRole('dialog', { name: 'Menu' });
    const account = within(drawer).getByRole('region', { name: 'Account' });
    expect(within(account).getByText(testUser.email)).toBeInTheDocument();
    expect(within(account).getByRole('button', { name: 'Sign out' })).toBeInTheDocument();
  });

  it('AppShell_MobileAccountMenu_ShowsEmailAndReachesAccountAndPrivacy', async () => {
    setViewportWidth(viewports.mobile);
    const { user, router } = await renderToday();
    const menuButton = within(screen.getByRole('banner')).getByRole('button', {
      name: 'Account menu',
    });
    expect(menuButton).toHaveAttribute('aria-expanded', 'false');
    expect(screen.getByText(testUser.email)).not.toBeVisible();

    await user.click(menuButton);

    expect(menuButton).toHaveAttribute('aria-expanded', 'true');
    expect(screen.getByText(testUser.email)).toBeVisible();
    expect(screen.getByRole('button', { name: 'Sign out' })).toBeInTheDocument();

    await user.click(screen.getByRole('link', { name: 'Account' }));

    expect(await screen.findByRole('heading', { level: 1, name: 'Account' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/account');
    expect(menuButton).toHaveAttribute('aria-expanded', 'false');
    expect(screen.getByRole('link', { name: 'Privacy notice' })).toHaveAttribute(
      'href',
      '/privacy',
    );
  });

  it('AppShell_MobileAccountMenuEscape_ClosesAndReturnsFocusToButton', async () => {
    setViewportWidth(viewports.mobile);
    const { user } = await renderToday();
    const menuButton = screen.getByRole('button', { name: 'Account menu' });
    await user.click(menuButton);
    await user.tab();
    expect(screen.getByRole('link', { name: 'Account' })).toHaveFocus();

    await user.keyboard('{Escape}');

    expect(menuButton).toHaveAttribute('aria-expanded', 'false');
    expect(menuButton).toHaveFocus();
    expect(screen.queryByRole('link', { name: 'Account' })).not.toBeInTheDocument();
  });

  it('AppShell_MobileAccountMenuTabOut_Closes', async () => {
    setViewportWidth(viewports.mobile);
    const { user } = await renderToday();
    const menuButton = screen.getByRole('button', { name: 'Account menu' });
    await user.click(menuButton);
    await user.tab(); // Account
    await user.tab(); // Sign out
    expect(screen.getByRole('button', { name: 'Sign out' })).toHaveFocus();

    await user.tab();

    expect(menuButton).toHaveAttribute('aria-expanded', 'false');
    expect(screen.queryByRole('button', { name: 'Sign out' })).not.toBeInTheDocument();
  });

  it('AppShell_MobileAccountMenuClickOutside_Closes', async () => {
    setViewportWidth(viewports.mobile);
    const { user } = await renderToday();
    const menuButton = screen.getByRole('button', { name: 'Account menu' });
    await user.click(menuButton);

    await user.click(screen.getByRole('heading', { level: 1, name: 'Today' }));

    expect(menuButton).toHaveAttribute('aria-expanded', 'false');
  });
});
