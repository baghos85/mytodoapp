import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { FormEvent } from 'react';
import { describe, expect, it, vi } from 'vitest';
import { Button } from './Button';

/** Long enough for jsdom to move focus off an element that can't have it (done on its next frame). */
const nextFrames = () => new Promise((resolve) => setTimeout(resolve, 100));

describe('Button', () => {
  it('Button_LoadingStartsAndEnds_KeepsFocusAndAnnouncesLoading', async () => {
    const { rerender } = render(<Button>Delete</Button>);
    const button = screen.getByRole('button', { name: 'Delete' });
    button.focus();

    rerender(<Button loading>Delete</Button>);
    await nextFrames();

    expect(button).toHaveAttribute('aria-disabled', 'true');
    expect(button).toHaveAttribute('aria-busy', 'true');

    rerender(<Button>Delete</Button>);
    await nextFrames();

    expect(button).not.toHaveAttribute('aria-disabled');
    expect(button).not.toHaveAttribute('aria-busy');
    expect(button).toHaveFocus();
  });

  it('Button_PressedWhileLoading_DoesNothing', async () => {
    const user = userEvent.setup();
    const onClick = vi.fn();
    const { rerender } = render(<Button onClick={onClick}>Delete</Button>);
    const button = screen.getByRole('button', { name: 'Delete' });
    await user.click(button);
    expect(onClick).toHaveBeenCalledTimes(1);

    rerender(
      <Button onClick={onClick} loading>
        Delete
      </Button>,
    );
    await user.click(button);
    button.focus();
    await user.keyboard('{Enter} ');

    expect(onClick).toHaveBeenCalledTimes(1);
  });

  it('Button_FormSubmittedWhileLoading_DoesNotSubmitAgain', async () => {
    const user = userEvent.setup();
    const onSubmit = vi.fn((event: FormEvent) => event.preventDefault());
    const form = (loading: boolean) => (
      <form onSubmit={onSubmit}>
        <input aria-label="Title" />
        <Button type="submit" loading={loading}>
          Save
        </Button>
      </form>
    );
    const { rerender } = render(form(false));
    await user.type(screen.getByLabelText('Title'), '{Enter}');
    expect(onSubmit).toHaveBeenCalledTimes(1);

    rerender(form(true));
    await user.type(screen.getByLabelText('Title'), '{Enter}');
    await user.click(screen.getByRole('button', { name: 'Save' }));
    await user.keyboard('{Enter} ');

    expect(onSubmit).toHaveBeenCalledTimes(1);
  });

  it('Button_Disabled_IsNativelyDisabled', () => {
    render(<Button disabled>Save</Button>);

    expect(screen.getByRole('button', { name: 'Save' })).toBeDisabled();
  });
});
