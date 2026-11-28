import type { UseQueryResult } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { NetworkError } from '../../shared/api/errors';
import { useOnlineStatus } from '../../shared/hooks/useOnlineStatus';
import { Button } from '../../shared/ui/Button';
import { Skeleton } from '../../shared/ui/Skeleton';
import styles from './TaskList.module.css';
import { TaskRow, type TaskRowProps } from './TaskRow';
import type { TaskCollectionDto, TaskDto } from './types';

export const LOAD_ERROR_MESSAGE = "Couldn't load tasks.";
export const OFFLINE_UNAVAILABLE_MESSAGE = "This page isn't available offline.";

interface TaskListProps extends Omit<TaskRowProps, 'task'> {
  tasks: readonly TaskDto[];
}

/** A `<ul>` of task rows. */
export function TaskList({ tasks, ...rowProps }: TaskListProps) {
  return (
    <ul className={styles.list}>
      {tasks.map((task) => (
        <TaskRow key={task.id} task={task} {...rowProps} />
      ))}
    </ul>
  );
}

interface TaskQueryStateProps {
  query: UseQueryResult<TaskCollectionDto>;
  /** Rendered once data is there (also while a background refetch runs or after it failed). */
  children: (data: TaskCollectionDto) => ReactNode;
}

/**
 * Loading, error and offline states of a task view (SPEC 6.5): skeleton rows while loading; "Couldn't
 * load tasks." with Retry on failure; "This page isn't available offline." when offline and nothing was
 * saved for this page.
 */
export function TaskQueryState({ query, children }: TaskQueryStateProps) {
  const online = useOnlineStatus();

  if (query.data) return children(query.data);

  if (query.isError) {
    if (!online && query.error instanceof NetworkError) {
      return <p className={styles.message}>{OFFLINE_UNAVAILABLE_MESSAGE}</p>;
    }
    return (
      <div role="alert" className={styles.error}>
        <p>{LOAD_ERROR_MESSAGE}</p>
        <Button variant="secondary" loading={query.isFetching} onClick={() => void query.refetch()}>
          Retry
        </Button>
      </div>
    );
  }

  return <Skeleton rows={3} label="Loading tasks…" />;
}
