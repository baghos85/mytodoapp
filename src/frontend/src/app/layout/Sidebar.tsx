import { Link, NavLink } from 'react-router';
import { openTaskCountLabel } from '../../features/lists/messages';
import { SidebarLists } from '../../features/lists/SidebarLists';
import { useTodayTasks } from '../../features/tasks/hooks';
import type { TaskCollectionDto } from '../../features/tasks/types';
import { useTimeZone } from '../../shared/hooks/useTimeZone';
import { useToday } from '../../shared/hooks/useToday';
import { CountLabel } from '../../shared/ui/CountLabel';
import { Icon } from '../../shared/ui/Icon';
import { SidebarAccount } from './AccountMenu';
import { sidebarNavItems, useNavItems } from './navItems';
import styles from './Sidebar.module.css';

interface SidebarProps {
  /** Called after a link is followed (the tablet drawer closes itself). */
  onNavigate?: () => void;
}

/** Desktop sidebar, also the content of the tablet drawer (SPEC 6.2). */
export function Sidebar({ onNavigate }: SidebarProps) {
  const items = useNavItems(sidebarNavItems);
  return (
    <div className={styles.sidebar}>
      <p className={styles.brand}>MyTodoApp</p>
      <nav aria-label="Main">
        <ul className={styles.list}>
          {items.map((item) => (
            <li key={item.to}>
              <NavLink
                to={item.to}
                onClick={onNavigate}
                className={({ isActive }) => `${styles.link} ${isActive ? styles.active : ''}`}
              >
                <Icon name={item.icon} />
                {item.to === '/today' ? <TodayLabel label={item.label} /> : item.label}
              </NavLink>
            </li>
          ))}
        </ul>
      </nav>
      <SidebarLists onNavigate={onNavigate} />
      <SidebarAccount onNavigate={onNavigate} />
      <p className={styles.footer}>
        <Link to="/privacy" onClick={onNavigate} className={styles.footerLink}>
          Privacy
        </Link>
      </p>
    </div>
  );
}

/** The response holds at most 500 tasks; `truncated` means more exist (SPEC 4.1, 6.2 Counts). */
function todayCount(data: TaskCollectionDto): { count: number | string; label: string } {
  if (data.truncated) return { count: '500+', label: 'more than 500 open tasks' };
  return { count: data.items.length, label: openTaskCountLabel(data.items.length) };
}

/**
 * "Today" with the number of tasks in the Today view (overdue + due today, SPEC 6.2), read from the same
 * query and key as `TodayPage`, so it shares its cache, invalidation and midnight rollover. Just "Today"
 * until the first response (or when it failed).
 */
function TodayLabel({ label }: { label: string }) {
  const timeZone = useTimeZone();
  const today = useToday(timeZone);
  const { data } = useTodayTasks(timeZone, today);
  if (!data) return label;
  const { count, label: countLabel } = todayCount(data);
  return <CountLabel label={label} count={count} countLabel={countLabel} />;
}
