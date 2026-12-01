import { act, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { describe, expect, it, vi } from 'vitest';
import { Dialog } from './Dialog';

function DialogHarness({ onClose }: { onClose?: () => void }) {
  const [open, setOpen] = useState(false);
  return (
    <>
      {/* Stands in for the page heading that the route focus moves to (#54). */}
      <h1 tabIndex={-1}>Page heading</h1>
      <button type="button" onClick={() => setOpen(true)}>
        Edit task
      </button>
      <Dialog
        open={open}
        title="Edit task"
        onClose={() => {
          setOpen(false);
          onClose?.();
        }}
      >
        <p>Dialog content</p>
      </Dialog>
    </>
  );
}

async function openDialog(onClose?: () => void) {
  const user = userEvent.setup();
  render(<DialogHarness onClose={onClose} />);
  const opener = screen.getByRole('button', { name: 'Edit task' });
  await user.click(opener);
  const dialog = screen.getByRole('dialog', { name: 'Edit task' });
  return { user, opener, dialog };
}

describe('Dialog', () => {
  it('Dialog_Opened_ShowsTitledDialogWithFocusInside', async () => {
    const { dialog } = await openDialog();

    expect(dialog).toHaveAttribute('open');
    expect(screen.getByText('Dialog content')).toBeInTheDocument();
    expect(dialog.contains(document.activeElement)).toBe(true);
  });

  it('Dialog_CloseButton_CallsOnClose', async () => {
    const onClose = vi.fn();
    const { user } = await openDialog(onClose);

    await user.click(screen.getByRole('button', { name: 'Close' }));

    expect(onClose).toHaveBeenCalledTimes(1);
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('Dialog_EscapePressed_ClosesAndCallsOnClose', async () => {
    const onClose = vi.fn();
    const { user } = await openDialog(onClose);

    await user.keyboard('{Escape}');

    expect(onClose).toHaveBeenCalledTimes(1);
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('Dialog_Closed_ReturnsFocusToOpener', async () => {
    const { user, opener } = await openDialog();

    await user.click(screen.getByRole('button', { name: 'Close' }));

    expect(opener).toHaveFocus();
  });

  it('Dialog_ClosedAfterOpenerWasDisabled_LeavesNoFocusInTheClosedDialog', async () => {
    const { opener, dialog } = await openDialog();
    expect(dialog.contains(document.activeElement)).toBe(true);
    // Can't take focus, like an opener that left the page.
    opener.setAttribute('disabled', '');

    // Synchronous up to the assertions: on its next frame jsdom itself moves focus out of a closed dialog.
    act(() => {
      (dialog as HTMLDialogElement).close();
    });

    expect(dialog).not.toHaveAttribute('open');
    expect(document.body).toHaveFocus();
  });

  it('Dialog_ClosedWithFocusOnBody_ReturnsFocusToOpener', async () => {
    const { opener, dialog } = await openDialog();
    act(() => {
      (document.activeElement as HTMLElement | null)?.blur();
    });
    expect(document.body).toHaveFocus();

    act(() => {
      (dialog as HTMLDialogElement).close();
    });

    expect(opener).toHaveFocus();
  });

  it('Dialog_FocusMovedOutsideBeforeCloseEvent_KeepsFocusWhereItIs', async () => {
    const onClose = vi.fn();
    const { opener, dialog } = await openDialog(onClose);
    const heading = screen.getByRole('heading', { name: 'Page heading', level: 1 });

    // Like a route change that closes the dialog: the page focuses its heading first, and the queued
    // `close` event arrives afterwards (#54).
    act(() => {
      heading.focus();
      (dialog as HTMLDialogElement).close();
    });

    expect(onClose).toHaveBeenCalledTimes(1);
    expect(heading).toHaveFocus();
    expect(opener).not.toHaveFocus();
  });

  it('Dialog_NestedDialogClosed_KeepsOuterDialogOpen', async () => {
    const user = userEvent.setup();
    const onOuterClose = vi.fn();
    function Nested() {
      const [inner, setInner] = useState(false);
      return (
        <Dialog open title="Edit task" onClose={onOuterClose}>
          <button type="button" onClick={() => setInner(true)}>
            Delete
          </button>
          <Dialog open={inner} title="Delete this task?" onClose={() => setInner(false)}>
            <p>Sure?</p>
          </Dialog>
        </Dialog>
      );
    }
    render(<Nested />);
    const opener = screen.getByRole('button', { name: 'Delete' });
    await user.click(opener);

    await user.keyboard('{Escape}');

    expect(screen.queryByRole('dialog', { name: 'Delete this task?' })).not.toBeInTheDocument();
    expect(screen.getByRole('dialog', { name: 'Edit task' })).toBeInTheDocument();
    expect(onOuterClose).not.toHaveBeenCalled();
    expect(opener).toHaveFocus();
  });
});
