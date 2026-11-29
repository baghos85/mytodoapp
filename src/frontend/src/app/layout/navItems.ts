import type { IconName } from '../../shared/ui/Icon';

export interface NavItem {
  to: string;
  label: string;
  icon: IconName;
}

/** Mobile bottom navigation (SPEC 6.2): the three views and "Lists" (`/lists`). */
export const navItems: readonly NavItem[] = [
  { to: '/today', label: 'Today', icon: 'today' },
  { to: '/upcoming', label: 'Upcoming', icon: 'upcoming' },
  { to: '/completed', label: 'Completed', icon: 'completed' },
  { to: '/lists', label: 'Lists', icon: 'lists' },
];

/**
 * Sidebar main navigation (desktop, tablet drawer; SPEC 6.2): the three views. The lists follow in the
 * sidebar's own "Lists" section instead of a link to `/lists`.
 */
export const sidebarNavItems: readonly NavItem[] = navItems.filter((item) => item.to !== '/lists');
