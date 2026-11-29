import { useCallback, useState } from 'react';
import type { TaskDto } from './types';

interface TaskDialogState {
  open: boolean;
  /** Edit mode when set; kept while closing so the title doesn't change mid-close. */
  task?: TaskDto;
}

/** Open/close state for a page's `TaskDialog` (create via "Add task", edit via a row). */
export function useTaskDialog() {
  const [state, setState] = useState<TaskDialogState>({ open: false });
  const openCreate = useCallback(() => setState({ open: true }), []);
  const openEdit = useCallback((task: TaskDto) => setState({ open: true, task }), []);
  const close = useCallback(() => setState((current) => ({ ...current, open: false })), []);
  return { ...state, openCreate, openEdit, close };
}
