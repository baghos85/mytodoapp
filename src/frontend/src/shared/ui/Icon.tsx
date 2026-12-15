export type IconName =
  | 'today'
  | 'upcoming'
  | 'completed'
  | 'lists'
  | 'assistant'
  | 'menu'
  | 'account'
  | 'plus'
  | 'overdue'
  | 'clock'
  | 'priorityHigh'
  | 'priorityMedium'
  | 'priorityLow';

const paths: Record<IconName, string> = {
  today:
    'M7 3v3M17 3v3M4 9h16M5 5h14a1 1 0 0 1 1 1v13a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1zM12 14h.01',
  upcoming:
    'M7 3v3M17 3v3M4 9h16M5 5h14a1 1 0 0 1 1 1v13a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1zM10 13l3 2-3 2',
  completed: 'M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zM8 12.5l2.5 2.5L16 9.5',
  lists: 'M9 6h11M9 12h11M9 18h11M4.5 6h.01M4.5 12h.01M4.5 18h.01',
  // Speech bubble.
  assistant:
    'M5 4h14a1 1 0 0 1 1 1v10a1 1 0 0 1-1 1H10l-4 4v-4H5a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1zM8 9h8M8 12h5',
  menu: 'M4 6h16M4 12h16M4 18h16',
  account: 'M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM4 20c0-3.3 3.6-6 8-6s8 2.7 8 6',
  plus: 'M12 5v14M5 12h14',
  // Clock face.
  overdue: 'M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zM12 7v5l-3 2',
  // Clock face with the hands the other way, so a task's time doesn't look like "Overdue".
  clock: 'M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zM12 7v5h4',
  // Double, single and no chevron: shape differs per priority, so it is not colour alone (SPEC 7.3).
  priorityHigh: 'M6 12l6-6 6 6M6 18l6-6 6 6',
  priorityMedium: 'M6 15l6-6 6 6',
  priorityLow: 'M6 9l6 6 6-6',
};

interface IconProps {
  name: IconName;
  /** Width and height in px (default 24). */
  size?: number;
}

/** Decorative line icon; the accessible name always comes from visible text or `aria-label`. */
export function Icon({ name, size = 24 }: IconProps) {
  return (
    <svg
      viewBox="0 0 24 24"
      width={size}
      height={size}
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
      focusable="false"
    >
      <path d={paths[name]} />
    </svg>
  );
}
