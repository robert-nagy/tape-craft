// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { LibrarySongs } from '../src/features/library-songs/LibrarySongs';
import { fetchSongs, type Song, type SongsAnswer } from '../src/features/library-songs/librarySongs.api';

beforeEach(() => void vi.useFakeTimers());

afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

const song = (position: number): Song => ({
  spotifyTrackId: `id-${position}`,
  name: `Song ${position + 1}`,
  artistNames: ['Ada', 'Bob'],
  albumName: `Album ${position + 1}`,
  durationMs: 187_000,
});
const page = (offset: number, count = 50): SongsAnswer => ({ kind: 'songs', songs: Array.from({ length: count }, (_, index) => song(offset + index)) });
/** Long enough for a page to be asked for and answered. */
const settle = () => act(async () => vi.advanceTimersByTimeAsync(100));

async function setUp(total: number, load = vi.fn(async (offset: number) => page(offset, Math.min(50, total - offset)))) {
  const onSignedOut = vi.fn();
  const list = (count: number, arriving = false) => (
    <LibrarySongs total={count} progress={1} arriving={arriving} onSignedOut={onSignedOut} load={load} />
  );
  const view = render(list(total));
  await settle();
  return { load, onSignedOut, show: (count: number, arriving?: boolean) => view.rerender(list(count, arriving)) };
}

const scroller = () => screen.getByRole('region', { name: 'List of songs' });
const rows = () => within(scroller()).getAllByRole('row').slice(1);
async function scrollTo(row: number) {
  scroller().scrollTop = row * 56;
  fireEvent.scroll(scroller());
}

describe('fetchSongs', () => {
  it('asks for one page without caching it', async () => {
    const fetcher = vi.fn(async () => new Response(JSON.stringify({ total: 1, songs: [song(0)] })));
    expect(await fetchSongs(100, fetcher)).toEqual({ kind: 'songs', songs: [song(0)] });
    expect(fetcher).toHaveBeenCalledWith('/api/library/songs?offset=100&limit=50', { cache: 'no-store', credentials: 'same-origin' });
  });

  it('tells an ended session from a failure', async () => {
    const status = (code: number) => vi.fn(async () => new Response('{}', { status: code }));
    expect(await fetchSongs(0, status(401))).toEqual({ kind: 'signed-out' });
    expect(await fetchSongs(0, status(503))).toEqual({ kind: 'unavailable' });
    expect(await fetchSongs(0, vi.fn(async () => Promise.reject(new TypeError('offline'))))).toEqual({ kind: 'unavailable' });
  });
});

describe('LibrarySongs', () => {
  it('AC-6, AC-15: shows each song with its details and a link to Spotify, and Spotify’s logo', async () => {
    await setUp(2);
    expect(rows().map((row) => within(row).getAllByRole('cell').map((cell) => cell.textContent))).toEqual([
      ['1', 'Song 1Ada, Bob', 'Album 1', '3:07'],
      ['2', 'Song 2Ada, Bob', 'Album 2', '3:07'],
    ]);
    const link = screen.getByRole('link', { name: 'Song 1' });
    expect(link.getAttribute('href')).toBe('https://open.spotify.com/track/id-0');
    expect(link.getAttribute('rel')).toBe('noreferrer');
    // Shortened texts can still be read in full.
    expect(link.getAttribute('title')).toContain('Song 1');
    expect(screen.getByRole('img', { name: 'Spotify' }).getAttribute('src')).toBe('/spotify-logo-black.svg');
  });

  it('AC-12: draws only the rows in view and loads their pages when they get there', async () => {
    const { load } = await setUp(10_000);
    expect(load.mock.calls).toEqual([[0]]);
    expect(rows().length).toBeLessThan(40);
    expect(screen.getByRole('table').getAttribute('aria-rowcount')).toBe('10001');

    await scrollTo(9_990);
    await settle();
    expect(load.mock.calls.slice(1)).toEqual([[9_950]]);
    expect(screen.getByRole('link', { name: 'Song 10000' })).toBeDefined();
    expect(rows().length).toBeLessThan(40);
    expect(rows().at(-1)!.getAttribute('aria-rowindex')).toBe('10001');

    // What was loaded is kept.
    await scrollTo(0);
    await settle();
    expect(screen.getByRole('link', { name: 'Song 1' })).toBeDefined();
    expect(load).toHaveBeenCalledTimes(2);
  });

  it('skips the pages that a fast scroll only passes', async () => {
    const { load } = await setUp(10_000);
    for (let row = 500; row <= 5_000; row += 500) await scrollTo(row);
    await settle();
    expect(load.mock.calls.map(([offset]) => offset)).toEqual([0, 4_950, 5_000]);
  });

  it('keeps the space of every row, whether drawn or not', async () => {
    await setUp(10_000);
    await scrollTo(5_000);
    const gaps = [...document.querySelectorAll<HTMLElement>('.gap')].map((gap) => parseInt(gap.style.height));
    expect(gaps.reduce((sum, height) => sum + height, 0) + rows().length * 56).toBe(10_000 * 56);
  });

  it('AC-6: adds songs as they are synced, marking only those', async () => {
    const load = vi.fn(async (offset: number) => page(offset));
    const { show } = await setUp(50, load);
    show(50, true);
    expect(document.querySelectorAll('.new')).toHaveLength(0);
    show(100, true);
    await scrollTo(60);
    await settle();
    expect(load.mock.calls).toEqual([[0], [50]]);
    expect(screen.getByRole('link', { name: 'Song 61' }).closest('tr')!.className).toBe('new');
    expect(screen.getByText('Getting more songs…')).toBeDefined();
  });

  it('keeps the row with the focus on the page while the listener scrolls', async () => {
    await setUp(10_000);
    const link = screen.getByRole('link', { name: 'Song 3' });
    act(() => link.focus());
    await scrollTo(5_000);
    expect(document.activeElement).toBe(link);
    expect(link.isConnected).toBe(true);
    act(() => link.blur());
    expect(link.isConnected).toBe(false);
  });

  it('says when songs could not be loaded, and tries again when asked', async () => {
    const load = vi.fn(async (): Promise<SongsAnswer> => ({ kind: 'unavailable' }));
    await setUp(2, load as never);
    await settle();
    expect(load).toHaveBeenCalledTimes(1);
    expect(screen.getByRole('alert').textContent).toMatch(/could not be loaded/);

    load.mockResolvedValue(page(0, 2));
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    await settle();
    expect(screen.queryByRole('alert')).toBeNull();
    expect(screen.getByRole('link', { name: 'Song 1' })).toBeDefined();
  });

  it('logs the listener out when the session has ended', async () => {
    const { onSignedOut } = await setUp(2, vi.fn(async () => ({ kind: 'signed-out' })) as never);
    expect(onSignedOut).toHaveBeenCalledWith('Your session has ended. Log in with Spotify again.');
  });
});
