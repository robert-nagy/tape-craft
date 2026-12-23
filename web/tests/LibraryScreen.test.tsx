// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { LibraryScreen } from '../src/LibraryScreen';
import type { SongsAnswer } from '../src/features/library-songs/librarySongs.api';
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
  const loadSongs = vi.fn(async (_offset: number): Promise<SongsAnswer> => ({ kind: 'songs', songs: [] }));
  const view = render(<LibraryScreen onSignedOut={onSignedOut} load={load} sync={sync} loadSongs={loadSongs} />);
  await act(async () => {});
  return { load, sync, loadSongs, onSignedOut, ...view };
}

const button = (name: string) => screen.getByRole('button', { name }) as HTMLButtonElement;
const unavailable = (name: string) => button(name).getAttribute('aria-disabled') === 'true';
const click = (name: string) => act(async () => void fireEvent.click(button(name)));
/** The count next to the tape. */
const progress = () => document.querySelector('.now p')?.textContent;
const announced = () => screen.getByRole('status').textContent;
const heading = () => screen.getByRole('heading').textContent;
/** Whether the pencil is in the hub; null when the tape has none. */
const pencilIn = () => document.querySelector('.pencil-place')?.classList.contains('in') ?? null;
const tape = () => document.querySelector('.tape')!;
/** The radii of the tape on the left and right reel. */
const reels = () => [...document.querySelectorAll('.reel')].map((reel) => Number(reel.querySelector('.wound')!.getAttribute('r')));

/** An answer that a test gives when it is ready. */
function held() {
  let give: (answer: SyncAnswer) => void = () => {};
  const promise = new Promise<SyncAnswer>((resolve) => (give = resolve));
  return { promise, give: (answer: SyncAnswer) => act(async () => give(answer)) };
}

describe('LibraryScreen', () => {
  it('reads nothing from Spotify before the listener asks', async () => {
    const { sync } = await setUp([status(idle)]);
    expect(heading()).toBe('Your tape is blank');
    expect(reels()).toEqual([50, 32]);
    expect(unavailable('Sync Liked Songs')).toBe(false);
    expect(sync).not.toHaveBeenCalled();
  });

  it('syncs page by page until the library is complete', async () => {
    const { sync } = await setUp([status(idle)], [saved(partial), saved(at('partial', 100, 120, 'r2')), saved(at('complete', 120, 120, 'r3'))]);
    await click('Sync Liked Songs');

    await waitFor(() => expect(progress()).toBe('120 songs'));
    expect(sync.mock.calls).toEqual([['start', 'r0'], ['continue', 'r1'], ['continue', 'r2']]);
    expect(unavailable('Sync again')).toBe(false);
  });

  it('resumes or starts over from saved progress', async () => {
    const { sync } = await setUp([status(partial)], [saved(at('complete', 120, 120, 'r2'))]);
    expect(button('Start over')).toBeDefined();
    await click('Resume');
    expect(sync.mock.calls).toEqual([['continue', 'r1']]);
  });

  it('shows that the library changed and starts over from the reloaded revision', async () => {
    const { sync } = await setUp(
      [status(partial), status(at('restartRequired', 50, 120, 'r9'))],
      [{ kind: 'problem', problem: 'library-changed' }, saved(at('complete', 40, 40, 'r10'))],
    );
    await click('Resume');

    expect(screen.getByText(/Your Liked Songs changed during the sync/)).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Resume' })).toBeNull();

    await click('Start over');
    expect(sync.mock.calls[1]).toEqual(['start', 'r9']);
    expect(progress()).toBe('40 songs');
  });

  it('shows what was saved when an answer is lost', async () => {
    const { sync } = await setUp(
      [status(partial), status(at('partial', 100, 120, 'r2'))],
      [{ kind: 'problem', problem: 'unclear' }, saved(at('complete', 120, 120, 'r3'))],
    );
    await click('Resume');

    expect(progress()).toBe('100 of 120 songs');
    expect(screen.getByRole('alert').textContent).toMatch(/shows what was saved/);

    await click('Resume');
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
    await click('Resume');
    expect(screen.getByRole('alert').textContent).toMatch(text);
    expect(load).toHaveBeenCalledTimes(2);
  });

  it('offers nothing while the progress is unknown', async () => {
    await setUp([status(partial), { kind: 'unavailable' }], [{ kind: 'problem', problem: 'unclear' }]);
    await click('Resume');
    expect(screen.getByRole('alert').textContent).toMatch(/Reload the page/);
    expect(screen.queryByRole('button')).toBeNull();
  });

  it('waits as long as Spotify asks before it can be tried again', async () => {
    vi.useFakeTimers();
    const { sync } = await setUp([status(partial), status(partial)], [{ kind: 'rate-limited', retryAfterSeconds: 90 }, saved(at('complete', 120, 120, 'r2'))]);
    await click('Resume');

    expect(screen.getByRole('alert').textContent).toMatch(/Try again in 2 minutes/);
    expect([unavailable('Resume'), unavailable('Start over')]).toEqual([true, true]);
    await click('Resume');
    await click('Start over');
    expect(sync).toHaveBeenCalledTimes(1);

    await act(async () => vi.advanceTimersByTime(89_000));
    expect(unavailable('Resume')).toBe(true);

    await act(async () => vi.advanceTimersByTime(1_000));
    expect(unavailable('Resume')).toBe(false);
    expect(screen.queryByRole('alert')).toBeNull();

    await click('Resume');
    expect(progress()).toBe('120 songs');
  });

  it('still says that the progress is unknown once such a wait is over', async () => {
    vi.useFakeTimers();
    await setUp([status(partial), { kind: 'unavailable' }], [{ kind: 'rate-limited', retryAfterSeconds: 1 }]);
    await click('Resume');
    await act(async () => vi.advanceTimersByTime(1_000));
    expect(screen.getByRole('alert').textContent).toMatch(/Reload the page/);
  });

  it('signs the listener out when the session has ended, at any point', async () => {
    const opened = await setUp([{ kind: 'signed-out' }]);
    expect(opened.onSignedOut).toHaveBeenCalledWith('Your session has ended. Log in with Spotify again.');
    cleanup();

    const syncing = await setUp([status(partial)], [{ kind: 'signed-out' }]);
    await click('Resume');
    expect(syncing.onSignedOut).toHaveBeenCalledWith('Your session has ended. Log in with Spotify again.');
  });

  it('asks for no further page once it is gone', async () => {
    const page = held();
    const { sync, unmount } = await setUp([status(idle)], [page.promise]);
    await click('Sync Liked Songs');

    unmount();
    await page.give(saved(partial));
    expect(sync).toHaveBeenCalledTimes(1);
  });

  it('AC-7: winds the tape with a pencil while a sync runs, and only then', async () => {
    const [first, second] = [held(), held()];
    await setUp([status(idle)], [first.promise, second.promise]);
    expect(pencilIn()).toBeNull();
    expect(document.querySelector('.winding')).toBeNull();

    await click('Sync Liked Songs');
    expect(tape().classList.contains('winding')).toBe(true);
    expect(pencilIn()).toBe(true);
    const drawingArea = tape().getAttribute('viewBox');
    expect(progress()).toBe('Asking Spotify for your songs…');

    await first.give(saved(at('partial', 50, 100, 'r1')));
    expect(reels()).toEqual([41, 41]);

    await second.give(saved(at('complete', 100, 100, 'r2')));
    expect(reels()).toEqual([32, 50]);
    expect(pencilIn()).toBe(false);
    expect(document.querySelector('.winding')).toBeNull();
    // Another area would make the cassette change its size.
    expect(tape().getAttribute('viewBox')).toBe(drawingArea);
    expect(heading()).toBe('All songs synced');
  });

  it('AC-9: stops after the page being read is saved, and can go on from there', async () => {
    const page = held();
    const { sync } = await setUp([status(idle)], [page.promise, saved(at('complete', 120, 120, 'r2'))]);
    await click('Sync Liked Songs');
    // The button that was pressed is gone, so the focus moves on to this one.
    expect(document.activeElement).toBe(button('Stop'));
    await click('Stop');
    expect(button('Stopping…')).toBe(document.activeElement);
    await click('Stopping…');

    await page.give(saved(partial));
    expect(sync).toHaveBeenCalledTimes(1);
    expect([heading(), progress()]).toEqual(['Sync stopped', '50 of 120 songs']);
    expect(tape().classList.contains('winding')).toBe(false);
    expect(pencilIn()).toBe(true);
    expect(button('Start over')).toBeDefined();
    expect(document.activeElement).toBe(button('Resume'));

    await click('Resume');
    expect(sync.mock.calls[1]).toEqual(['continue', 'r1']);
    expect(heading()).toBe('All songs synced');
  });

  it('is done when the page being read was the last one', async () => {
    const page = held();
    await setUp([status(partial)], [page.promise]);
    await click('Resume');
    await click('Stop');
    await page.give(saved(at('complete', 120, 120, 'r2')));
    expect(heading()).toBe('All songs synced');
  });

  it('announces the start, every ten percent and the end, but not every page', async () => {
    const pages = [held(), held(), held(), held()];
    await setUp([status(idle)], pages.map((page) => page.promise));
    expect(announced()).toBe('');
    await click('Sync Liked Songs');
    expect(announced()).toBe('Sync started.');

    await pages[0]!.give(saved(at('partial', 50, 1000, 'r1')));
    expect(announced()).toBe('Sync started.');
    await pages[1]!.give(saved(at('partial', 100, 1000, 'r2')));
    expect(announced()).toBe('10 percent synced.');
    await pages[2]!.give(saved(at('partial', 150, 1000, 'r3')));
    expect(announced()).toBe('10 percent synced.');
    await pages[3]!.give(saved(at('complete', 1000, 1000, 'r4')));
    expect(announced()).toBe('All songs synced: 1,000 songs.');
  });

  it('announces a stop, and nothing about a sync from before', async () => {
    const page = held();
    await setUp([status(partial)], [page.promise]);
    expect(announced()).toBe('');
    await click('Resume');
    await click('Stop');
    await page.give(saved(at('partial', 100, 120, 'r2')));
    expect(announced()).toBe('Sync stopped: 100 of 120 songs.');
  });

  it('AC-10: shows a synced library with a full tape', async () => {
    const { sync } = await setUp([status(at('complete', 1, 1, 'r5'))]);
    expect([heading(), progress()]).toEqual(['All songs synced', '1 song']);
    expect(reels()).toEqual([32, 50]);
    expect(sync).not.toHaveBeenCalled();
  });

  it('says that there are no Liked Songs instead of showing a full tape', async () => {
    await setUp([status(at('complete', 0, 0, 'r5'))]);
    expect(heading()).toBe('Your tape is blank');
    expect(screen.getByText(/no Liked Songs for you yet/)).toBeDefined();
    expect(reels()).toEqual([50, 32]);
  });

  it('offers only to start over when the library changed on the first page', async () => {
    await setUp([status(at('restartRequired', 0, null, 'r5'))]);
    expect(screen.getAllByRole('button').map((entry) => entry.textContent)).toEqual(['Start over']);
    expect(progress()).toBe('No songs saved yet');
  });

  it('moves the focus on when the button that was pressed goes away', async () => {
    const page = held();
    await setUp([status(partial)], [page.promise]);
    expect(document.activeElement).toBe(document.body);
    button('Start over').focus();
    await click('Start over');
    expect(document.activeElement).toBe(button('Stop'));
    cleanup();

    const first = held();
    await setUp([status(idle), status(idle)], [first.promise]);
    button('Sync Liked Songs').focus();
    await click('Sync Liked Songs');
    await first.give({ kind: 'problem', problem: 'spotify-failed' });
    expect(document.activeElement).toBe(button('Sync Liked Songs'));
  });

  it.each([
    [idle, 'Sync Liked Songs', 'Sync Liked Songs'],
    [partial, 'Resume', 'Resume'],
  ])('keeps the focus when Spotify limits requests (%#)', async (from, pressed, afterwards) => {
    const page = held();
    await setUp([status(from), status(from)], [page.promise]);
    button(pressed).focus();
    await click(pressed);
    expect(document.activeElement).toBe(button('Stop'));
    await page.give({ kind: 'rate-limited', retryAfterSeconds: 90 });
    expect(document.activeElement).toBe(button(afterwards));
    // jsdom leaves the focus on a disabled button, browsers do not.
    expect(button(afterwards).disabled).toBe(false);
  });

  it('keeps the list when a failed page changed nothing, and renews it when another tab moved on', async () => {
    vi.useFakeTimers();
    const { loadSongs } = await setUp(
      [status(partial), status(partial), status(at('partial', 100, 120, 'r7'))],
      [{ kind: 'problem', problem: 'spotify-failed' }, { kind: 'problem', problem: 'out-of-date' }],
    );
    await act(async () => vi.advanceTimersByTime(100));
    await click('Resume');
    await act(async () => vi.advanceTimersByTime(100));
    expect(loadSongs.mock.calls).toEqual([[0]]);

    await click('Resume');
    await act(async () => vi.advanceTimersByTime(100));
    expect(loadSongs.mock.calls).toEqual([[0], [0]]);
  });

  it('empties the list when it starts over, and brings it back when that fails', async () => {
    vi.useFakeTimers();
    const page = held();
    const { loadSongs } = await setUp([status(partial), status(partial)], [page.promise]);
    await act(async () => vi.advanceTimersByTime(100));
    expect(loadSongs.mock.calls).toEqual([[0]]);

    await click('Start over');
    expect(document.querySelectorAll('tbody tr')).toHaveLength(0);
    await act(async () => vi.advanceTimersByTime(100));
    expect(loadSongs).toHaveBeenCalledTimes(1);

    await page.give({ kind: 'problem', problem: 'spotify-failed' });
    await act(async () => vi.advanceTimersByTime(100));
    expect(document.querySelectorAll('tbody tr').length).toBeGreaterThan(0);
    expect(loadSongs.mock.calls).toEqual([[0], [0]]);
  });
});
