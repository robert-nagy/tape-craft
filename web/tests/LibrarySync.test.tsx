// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { LibrarySync } from '../src/features/library-sync/LibrarySync';
import type { StatusAnswer, SyncAnswer, SyncPhase, SyncStatus } from '../src/features/library-sync/librarySync.api';

afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

const at = (phase: SyncPhase, stored: number, total: number | null, revision: string): SyncStatus => ({ phase, stored, total, revision });
const status = (value: SyncStatus): StatusAnswer => ({ kind: 'status', status: value });
const saved = (value: SyncStatus): SyncAnswer => ({ kind: 'saved', status: value });

const idle = at('idle', 0, null, 'r0');
const partial = at('partial', 50, 120, 'r1');

/** Renders the controls; each load and each sync takes the next answer. */
async function setUp(loads: StatusAnswer[], syncs: (SyncAnswer | Promise<SyncAnswer>)[] = []) {
  const load = vi.fn(async () => loads.shift() ?? Promise.reject(new Error('unexpected load')));
  const sync = vi.fn(async (_action: string, _revision: string) => syncs.shift() ?? Promise.reject(new Error('unexpected sync')));
  const onSignedOut = vi.fn();
  const view = render(<LibrarySync onSignedOut={onSignedOut} load={load} sync={sync} />);
  await act(async () => {});
  return { load, sync, onSignedOut, ...view };
}

const button = (name: string) => screen.getByRole('button', { name }) as HTMLButtonElement;
const click = (name: string) => act(async () => void fireEvent.click(button(name)));
const progress = () => screen.getByRole('status').textContent;

describe('LibrarySync', () => {
  it('reads nothing from Spotify before the listener asks', async () => {
    const { sync } = await setUp([status(idle)]);
    expect(progress()).toBe('Ready to sync');
    expect(button('Sync Liked Songs').disabled).toBe(false);
    expect(sync).not.toHaveBeenCalled();
  });

  it('syncs page by page until the library is complete', async () => {
    const { sync } = await setUp([status(idle)], [saved(partial), saved(at('partial', 100, 120, 'r2')), saved(at('complete', 120, 120, 'r3'))]);
    await click('Sync Liked Songs');

    await waitFor(() => expect(progress()).toBe('120 of 120'));
    expect(sync.mock.calls).toEqual([['start', 'r0'], ['continue', 'r1'], ['continue', 'r2']]);
    expect(button('Sync Liked Songs').disabled).toBe(false);
  });

  it('resumes or starts over from saved progress', async () => {
    const { sync } = await setUp([status(partial)], [saved(at('complete', 120, 120, 'r2'))]);
    expect(button('Start over')).toBeDefined();
    await click('Resume sync');
    expect(sync.mock.calls).toEqual([['continue', 'r1']]);
  });

  it('shows that the library changed and starts over from the reloaded revision', async () => {
    const { sync } = await setUp(
      [status(partial), status(at('restartRequired', 50, 120, 'r9'))],
      [{ kind: 'problem', problem: 'library-changed' }, saved(at('complete', 40, 40, 'r10'))],
    );
    await click('Resume sync');

    expect(screen.getByText(/The library changed during sync/)).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Resume sync' })).toBeNull();

    await click('Start over');
    expect(sync.mock.calls[1]).toEqual(['start', 'r9']);
    expect(progress()).toBe('40 of 40');
  });

  it('shows what was saved when an answer is lost', async () => {
    const { sync } = await setUp(
      [status(partial), status(at('partial', 100, 120, 'r2'))],
      [{ kind: 'problem', problem: 'unclear' }, saved(at('complete', 120, 120, 'r3'))],
    );
    await click('Resume sync');

    expect(progress()).toBe('100 of 120');
    expect(screen.getByRole('alert').textContent).toMatch(/shows what was saved/);

    await click('Resume sync');
    expect(sync.mock.calls[1]).toEqual(['continue', 'r2']);
    expect(screen.queryByRole('alert')).toBeNull();
  });

  it.each([
    ['busy', /another tab/],
    ['out-of-date', /another tab/],
    ['track-unsupported', /Spotify does not identify.*local file/],
    ['library-too-large', /10,000/],
    ['page-unusable', /incomplete/],
    ['spotify-failed', /Spotify did not answer/],
    ['storage-unavailable', /storage/],
  ] as const)('explains %s and reloads the progress', async (problem, text) => {
    const { load } = await setUp([status(partial), status(partial)], [{ kind: 'problem', problem }]);
    await click('Resume sync');
    expect(screen.getByRole('alert').textContent).toMatch(text);
    expect(load).toHaveBeenCalledTimes(2);
  });

  it('offers nothing while the progress is unknown', async () => {
    await setUp([status(partial), { kind: 'unavailable' }], [{ kind: 'problem', problem: 'unclear' }]);
    await click('Resume sync');
    expect(screen.getByRole('alert').textContent).toMatch(/Reload the page/);
    expect(screen.queryByRole('button')).toBeNull();
  });

  it('waits as long as Spotify asks before it can be tried again', async () => {
    vi.useFakeTimers();
    await setUp([status(partial), status(partial)], [{ kind: 'rate-limited', retryAfterSeconds: 90 }, saved(at('complete', 120, 120, 'r2'))]);
    await click('Resume sync');

    expect(screen.getByRole('alert').textContent).toMatch(/Try again in 2 minutes/);
    expect([button('Resume sync').disabled, button('Start over').disabled]).toEqual([true, true]);

    await act(async () => vi.advanceTimersByTime(89_000));
    expect(button('Resume sync').disabled).toBe(true);

    await act(async () => vi.advanceTimersByTime(1_000));
    expect(button('Resume sync').disabled).toBe(false);
    expect(screen.queryByRole('alert')).toBeNull();

    await click('Resume sync');
    expect(progress()).toBe('120 of 120');
  });

  it('still says that the progress is unknown once such a wait is over', async () => {
    vi.useFakeTimers();
    await setUp([status(partial), { kind: 'unavailable' }], [{ kind: 'rate-limited', retryAfterSeconds: 1 }]);
    await click('Resume sync');
    await act(async () => vi.advanceTimersByTime(1_000));
    expect(screen.getByRole('alert').textContent).toMatch(/Reload the page/);
  });

  it('signs the listener out when the session has ended, at any point', async () => {
    const opened = await setUp([{ kind: 'signed-out' }]);
    expect(opened.onSignedOut).toHaveBeenCalledWith('Sign in with Spotify again.');
    cleanup();

    const syncing = await setUp([status(partial)], [{ kind: 'signed-out' }]);
    await click('Resume sync');
    expect(syncing.onSignedOut).toHaveBeenCalledWith('Sign in with Spotify again.');
  });

  it('asks for no further page once it is gone', async () => {
    let finish: (answer: SyncAnswer) => void = () => {};
    const { sync, unmount } = await setUp([status(idle)], [new Promise<SyncAnswer>((resolve) => (finish = resolve))]);
    await click('Sync Liked Songs');
    expect(button('Sync Liked Songs').disabled).toBe(true);

    unmount();
    await act(async () => finish(saved(partial)));
    expect(sync).toHaveBeenCalledTimes(1);
  });
});
