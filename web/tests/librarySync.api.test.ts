import { describe, expect, it, vi } from 'vitest';
import { fetchSyncStatus, syncPage } from '../src/features/library-sync/librarySync.api';

const status = { phase: 'partial', stored: 50, total: 120, revision: 'r1' };

const answer = (body: unknown, code = 200, headers: Record<string, string> = {}) =>
  vi.fn(async () => new Response(JSON.stringify(body), { status: code, headers }));

const offline = () => vi.fn(async () => Promise.reject(new TypeError('offline')));

describe('fetchSyncStatus', () => {
  it('asks for the saved progress, without caching', async () => {
    const fetcher = answer(status);
    expect(await fetchSyncStatus(fetcher)).toEqual({ kind: 'status', status });
    expect(fetcher).toHaveBeenCalledWith('/api/library/sync', { cache: 'no-store', credentials: 'same-origin' });
  });

  it('tells a missing session from a server that cannot answer', async () => {
    expect(await fetchSyncStatus(answer({}, 401))).toEqual({ kind: 'signed-out' });
    expect(await fetchSyncStatus(answer({}, 503))).toEqual({ kind: 'unavailable' });
    expect(await fetchSyncStatus(offline())).toEqual({ kind: 'unavailable' });
  });
});

describe('syncPage', () => {
  it('sends the action and the revision it was made from', async () => {
    const fetcher = answer(status);
    expect(await syncPage('continue', 'r0', fetcher)).toEqual({ kind: 'saved', status });
    expect(fetcher).toHaveBeenCalledWith('/api/library/sync', {
      method: 'POST',
      credentials: 'same-origin',
      headers: { 'Content-Type': 'application/json' },
      body: '{"action":"continue","revision":"r0"}',
    });
  });

  it.each([
    [409, 'sync_busy', 'busy'],
    [409, 'sync_out_of_date', 'out-of-date'],
    [409, 'library_changed', 'library-changed'],
    [502, 'spotify_page_unusable', 'page-unusable'],
    [502, 'track_unsupported', 'track-unsupported'],
    [502, 'library_too_large', 'library-too-large'],
    [502, 'spotify_failed', 'spotify-failed'],
    [503, 'storage_unavailable', 'storage-unavailable'],
    [500, 'something_new', 'unclear'],
    [500, 'toString', 'unclear'],
  ])('reads a %i answer with the code %s as %s', async (code, name, problem) => {
    expect(await syncPage('start', 'r0', answer({ code: name }, code))).toEqual({ kind: 'problem', problem });
  });

  it('cannot tell what happened when a proxy answers or no answer arrives', async () => {
    const unclear = { kind: 'problem', problem: 'unclear' };
    expect(await syncPage('start', 'r0', vi.fn(async () => new Response('<h1>Bad gateway</h1>', { status: 502 })))).toEqual(unclear);
    expect(await syncPage('start', 'r0', vi.fn(async () => new Response('{', { status: 200 })))).toEqual(unclear);
    expect(await syncPage('start', 'r0', offline())).toEqual(unclear);
  });

  it('reads how long Spotify wants TapeCraft to wait', async () => {
    expect(await syncPage('start', 'r0', answer({}, 401))).toEqual({ kind: 'signed-out' });
    expect(await syncPage('start', 'r0', answer({}, 429, { 'Retry-After': '30' }))).toEqual({ kind: 'rate-limited', retryAfterSeconds: 30 });
    expect(await syncPage('start', 'r0', answer({}, 429))).toEqual({ kind: 'rate-limited', retryAfterSeconds: 60 });
  });
});
