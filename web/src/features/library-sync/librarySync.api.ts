import { readProblemCode } from '../../problem';

export type SyncPhase = 'idle' | 'partial' | 'restartRequired' | 'complete';

export type SyncStatus = {
  phase: SyncPhase;
  stored: number;
  /** Null until the first page is read. */
  total: number | null;
  /** Sent back with the next request, so that the server notices when this status is out of date. */
  revision: string;
};

export type SyncAction = 'start' | 'continue';

/** Why a page was not saved. Unclear: no answer from TapeCraft arrived, so the page may have been saved. */
export type SyncProblem =
  | 'busy'
  | 'out-of-date'
  | 'library-changed'
  | 'page-unusable'
  | 'track-unsupported'
  | 'library-too-large'
  | 'spotify-failed'
  | 'storage-unavailable'
  | 'unclear';

export type StatusAnswer = { kind: 'status'; status: SyncStatus } | { kind: 'signed-out' } | { kind: 'unavailable' };

export type SyncAnswer =
  | { kind: 'saved'; status: SyncStatus }
  | { kind: 'signed-out' }
  | { kind: 'rate-limited'; retryAfterSeconds: number }
  | { kind: 'problem'; problem: SyncProblem };

const path = '/api/library/sync';

/** How long to wait when Spotify limits requests without saying for how long. */
const defaultRetryAfterSeconds = 60;

const problems: Record<string, SyncProblem> = {
  sync_busy: 'busy',
  sync_out_of_date: 'out-of-date',
  library_changed: 'library-changed',
  spotify_page_unusable: 'page-unusable',
  track_unsupported: 'track-unsupported',
  library_too_large: 'library-too-large',
  spotify_failed: 'spotify-failed',
  storage_unavailable: 'storage-unavailable',
};

/** Asks how far the sync got. Nothing is read from Spotify. */
export async function fetchSyncStatus(fetcher: typeof fetch = fetch): Promise<StatusAnswer> {
  try {
    const response = await fetcher(path, { cache: 'no-store', credentials: 'same-origin' });
    if (response.status === 401) return { kind: 'signed-out' };
    if (!response.ok) return { kind: 'unavailable' };

    return { kind: 'status', status: (await response.json()) as SyncStatus };
  } catch {
    return { kind: 'unavailable' };
  }
}

/** Asks the server to read one page from Spotify and save it. */
export async function syncPage(action: SyncAction, revision: string, fetcher: typeof fetch = fetch): Promise<SyncAnswer> {
  try {
    const response = await fetcher(path, {
      method: 'POST',
      credentials: 'same-origin',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ action, revision }),
    });
    if (response.ok) return { kind: 'saved', status: (await response.json()) as SyncStatus };
    if (response.status === 401) return { kind: 'signed-out' };
    if (response.status === 429) return { kind: 'rate-limited', retryAfterSeconds: retryAfter(response) };

    const code = await readProblemCode(response);
    return { kind: 'problem', problem: (code !== null && Object.hasOwn(problems, code) && problems[code]) || 'unclear' };
  } catch {
    return { kind: 'problem', problem: 'unclear' };
  }
}

function retryAfter(response: Response): number {
  const seconds = Number(response.headers.get('Retry-After'));
  return Number.isFinite(seconds) && seconds > 0 ? seconds : defaultRetryAfterSeconds;
}
