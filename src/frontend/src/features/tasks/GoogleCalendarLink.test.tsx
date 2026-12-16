import { screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { renderWithProviders } from '../../test/renderWithProviders';
import { fixClock, makeTask, stubTaskApi, TIME_ZONE } from '../../test/taskApi';
import { TaskDialog } from './TaskDialog';
import type { TaskDto } from './types';

const LINK_NAME = 'Add to Google Calendar (opens in a new tab)';
const HELP = 'Adds a copy to Google Calendar. Later changes to this task don’t update it.';

function renderDialog(task?: TaskDto) {
  stubTaskApi(task ? [task] : []);
  const result = renderWithProviders(<TaskDialog open task={task} onClose={() => undefined} />);
  const dialog = screen.getByRole('dialog', { name: task ? 'Edit task' : 'New task' });
  return { ...result, dialog: within(dialog) };
}

function goOffline() {
  vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false);
  window.dispatchEvent(new Event('offline'));
}

beforeEach(() => {
  fixClock();
});

afterEach(() => {
  vi.useRealTimers();
  vi.restoreAllMocks();
});

describe('TaskDialog: Add to Google Calendar', () => {
  it('EditDialog_DatedTask_LinksToGoogleInNewTabWithHelpText', () => {
    const { dialog } = renderDialog(makeTask({ title: 'Buy milk', dueDate: '2026-12-15' }));

    const link = dialog.getByRole('link', { name: LINK_NAME });
    // Tests run in the browser zone America/Los_Angeles (vite.config.ts).
    expect(link).toHaveAttribute(
      'href',
      'https://calendar.google.com/calendar/render?action=TEMPLATE&text=Buy+milk' +
        `&dates=20261215%2F20261216&ctz=${encodeURIComponent(TIME_ZONE)}`,
    );
    expect(link).toHaveAttribute('target', '_blank');
    expect(link).toHaveAttribute('rel', 'noopener noreferrer');
    expect(link).toHaveAccessibleDescription(HELP);
  });

  it('EditDialog_TimedTask_LinksToATimeBlockInTheBrowserZone', () => {
    const { dialog } = renderDialog(
      makeTask({ title: 'Buy milk', dueDate: '2026-12-15', dueTime: '23:30', durationMinutes: 90 }),
    );

    const link = dialog.getByRole('link', { name: LINK_NAME });
    expect(link).toHaveAttribute(
      'href',
      'https://calendar.google.com/calendar/render?action=TEMPLATE&text=Buy+milk' +
        `&dates=20261215T233000%2F20261216T010000&ctz=${encodeURIComponent(TIME_ZONE)}`,
    );
    expect(link).toHaveAccessibleDescription(HELP);
  });

  it('EditDialog_UnsavedTimeAndDurationEdits_LinkKeepsSavedValues', async () => {
    const { dialog, user } = renderDialog(
      makeTask({ title: 'Buy milk', dueDate: '2026-12-15', dueTime: '09:30', durationMinutes: 60 }),
    );

    await user.click(dialog.getByRole('button', { name: 'Clear time' }));

    const href = dialog.getByRole('link', { name: LINK_NAME }).getAttribute('href') ?? '';
    expect(new URL(href).searchParams.get('dates')).toBe('20261215T093000/20261215T103000');
  });

  it('EditDialog_UndatedTask_ShowsNoLink', () => {
    const { dialog } = renderDialog(makeTask({ title: 'Someday', dueDate: null }));

    expect(dialog.getByRole('button', { name: 'Save' })).toBeInTheDocument();
    expect(dialog.queryByRole('link', { name: /Google Calendar/ })).not.toBeInTheDocument();
    expect(dialog.queryByText(HELP)).not.toBeInTheDocument();
  });

  it('CreateDialog_WithDefaultDueDate_ShowsNoLink', () => {
    stubTaskApi([]);
    renderWithProviders(<TaskDialog open defaultDueDate="2026-12-15" onClose={() => undefined} />);

    const dialog = within(screen.getByRole('dialog', { name: 'New task' }));
    expect(dialog.queryByRole('link', { name: /Google Calendar/ })).not.toBeInTheDocument();
  });

  it('EditDialog_UnsavedDateAndTitleEdits_LinkKeepsSavedValues', async () => {
    const { dialog, user } = renderDialog(makeTask({ title: 'Buy milk', dueDate: '2026-12-15' }));

    await user.clear(dialog.getByLabelText(/Title/));
    await user.type(dialog.getByLabelText(/Title/), 'Changed');
    await user.click(dialog.getByRole('button', { name: 'Clear date' }));

    const href = dialog.getByRole('link', { name: LINK_NAME }).getAttribute('href') ?? '';
    const params = new URL(href).searchParams;
    expect(params.get('text')).toBe('Buy milk');
    expect(params.get('dates')).toBe('20261215/20261216');
  });

  it('EditDialog_Offline_LinkStaysAvailable', () => {
    goOffline();
    const { dialog } = renderDialog(makeTask({ title: 'Buy milk', dueDate: '2026-12-15' }));

    expect(dialog.getByRole('button', { name: 'Save' })).toBeDisabled();
    const link = dialog.getByRole('link', { name: LINK_NAME });
    expect(link).not.toHaveAttribute('aria-disabled');
    expect(link).toHaveAttribute('href');
  });

  it('EditDialog_Keyboard_TabReachesTheLink', async () => {
    const { dialog, user } = renderDialog(makeTask({ title: 'Buy milk', dueDate: '2026-12-15' }));
    const link = dialog.getByRole('link', { name: LINK_NAME });

    for (let i = 0; i < 20 && document.activeElement !== link; i++) await user.tab();

    expect(link).toHaveFocus();
  });
});
