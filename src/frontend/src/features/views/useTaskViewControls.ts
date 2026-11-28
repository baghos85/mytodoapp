import { useId } from 'react';
import { useOnlineStatus } from '../../shared/hooks/useOnlineStatus';
import { useTaskCompletion } from '../tasks/hooks';
import { useTaskDialog } from '../tasks/useTaskDialog';

/**
 * What every task view needs: completion toggle, the task dialog state, and the offline state. While
 * offline every mutating control is disabled and described by the element with `offlineId` (SPEC 6.5).
 */
export function useTaskViewControls() {
  const online = useOnlineStatus();
  const offlineId = useId();
  const { toggle } = useTaskCompletion();
  const dialog = useTaskDialog();

  return {
    online,
    offlineId,
    dialog,
    /** Props shared by every `TaskList` / `TaskRow` of the view. */
    rowProps: {
      onToggle: toggle,
      onEdit: dialog.openEdit,
      disabled: !online,
      describedBy: online ? undefined : offlineId,
    },
  };
}
