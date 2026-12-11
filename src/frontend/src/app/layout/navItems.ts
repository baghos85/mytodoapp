import { useAssistantStatus } from '../../features/assistant/hooks';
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

/** The AI assistant (SPEC 11.14): last in both navigations, only when `GET /assistant/status` allows it. */
export const assistantNavItem: NavItem = {
  to: '/assistant',
  label: 'Assistant',
  icon: 'assistant',
};

/**
 * `items` plus "Assistant" when the user may use it (SPEC 11.14, AI6). Without access, or until the status
 * has loaded (or when it failed), the navigation is exactly as before.
 */
export function useNavItems(items: readonly NavItem[]): readonly NavItem[] {
  const { data } = useAssistantStatus();
  return data?.available ? [...items, assistantNavItem] : items;
}
