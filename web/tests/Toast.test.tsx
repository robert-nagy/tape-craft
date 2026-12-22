// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { Toast } from '../src/Toast';

beforeEach(() => void vi.useFakeTimers());

afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

function setUp() {
  const onClose = vi.fn();
  const view = render(<Toast text={null} onClose={onClose} />);
  view.rerender(<Toast text="Done." onClose={onClose} />);
  return { onClose, toast: screen.getByText('Done.').parentElement! };
}

const wait = (ms: number) => act(async () => vi.advanceTimersByTime(ms));

describe('Toast', () => {
  it('is announced, because its place is there before its text', () => {
    render(<Toast text={null} onClose={() => {}} />);
    expect(screen.getByRole('status').textContent).toBe('');
  });

  it('closes on its own after five seconds', async () => {
    const { onClose } = setUp();
    await wait(4_999);
    expect(onClose).not.toHaveBeenCalled();
    await wait(1);
    expect(onClose).toHaveBeenCalledTimes(1);
  });

  it('closes at once with its button', () => {
    const { onClose } = setUp();
    fireEvent.click(screen.getByRole('button', { name: 'Close message' }));
    expect(onClose).toHaveBeenCalledTimes(1);
  });

  it.each([
    ['the pointer is on it', fireEvent.mouseEnter, fireEvent.mouseLeave],
    ['it has the focus', fireEvent.focus, fireEvent.blur],
  ])('waits while %s, then gives the full time again', async (_when, enter, leave) => {
    const { onClose, toast } = setUp();
    await wait(4_000);
    enter(toast);
    await wait(60_000);
    expect(onClose).not.toHaveBeenCalled();
    leave(toast);
    await wait(4_999);
    expect(onClose).not.toHaveBeenCalled();
    await wait(1);
    expect(onClose).toHaveBeenCalledTimes(1);
  });
});
