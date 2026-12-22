import { useEffect, useRef, useState } from 'react';
import { fetchSyncStatus, syncPage, type SyncAction, type SyncProblem, type SyncStatus } from './librarySync.api';

const unavailable = 'Library status is unavailable. Reload the page to try again.';
const sessionEnded = 'Sign in with Spotify again.';

const problems: Record<SyncProblem, string | null> = {
  busy: 'Your library is already being synced, perhaps in another tab. Try again in a moment.',
  'out-of-date': 'The sync moved on, perhaps in another tab. This now shows its latest progress.',
  // The reloaded progress says so itself.
  'library-changed': null,
  'page-unusable': 'Spotify sent an incomplete list of songs. Try again later.',
  'track-unsupported':
    'Your Liked Songs hold a track that Spotify does not identify, such as a local file. Remove it from Liked Songs in Spotify, then start over.',
  'library-too-large': 'TapeCraft can sync up to 10,000 Liked Songs, and your library holds more.',
  'spotify-failed': 'Spotify did not answer. Try again later.',
  'storage-unavailable': 'TapeCraft’s storage is unavailable. Try again in a moment.',
  unclear: 'Sync stopped without a clear answer. This now shows what was saved.',
};

type Props = {
  /** Called when the session has ended, with what to tell the listener. */
  onSignedOut: (notice: string) => void;
  load?: typeof fetchSyncStatus;
  sync?: (action: SyncAction, revision: string) => ReturnType<typeof syncPage>;
};

export function LibrarySync({ onSignedOut, load = fetchSyncStatus, sync = syncPage }: Props) {
  // Null while the progress is unknown; nothing can be started from it then.
  const [status, setStatus] = useState<SyncStatus | null>(null);
  const [syncing, setSyncing] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  const [waitSeconds, setWaitSeconds] = useState<number | null>(null);
  const mounted = useRef(true);

  useEffect(() => {
    mounted.current = true;
    void reload();

    return () => {
      mounted.current = false;
    };
  }, []);

  // Spotify said how long to wait: nothing can be tried until then.
  useEffect(() => {
    if (waitSeconds === null) return;

    const timer = setTimeout(() => setWaitSeconds(null), waitSeconds * 1000);
    return () => clearTimeout(timer);
  }, [waitSeconds]);

  /** Shows the saved progress, and `why` it had to be asked for. */
  async function reload(why: string | null = null) {
    const answer = await load();
    if (!mounted.current) return;

    if (answer.kind === 'signed-out') {
      onSignedOut(sessionEnded);
      return;
    }

    setStatus(answer.kind === 'status' ? answer.status : null);
    setProblem(answer.kind === 'status' ? why : unavailable);
  }

  async function run(action: SyncAction, from: SyncStatus) {
    setSyncing(true);
    setProblem(null);
    await syncPages(action, from);
    if (mounted.current) setSyncing(false);
  }

  /** Asks for one page after the other until the library is complete or a page is not saved. */
  async function syncPages(action: SyncAction, from: SyncStatus) {
    let current = from;
    let next = action;

    while (true) {
      const answer = await sync(next, current.revision);
      if (!mounted.current) return;

      if (answer.kind === 'signed-out') {
        onSignedOut(sessionEnded);
        return;
      }

      if (answer.kind === 'rate-limited') {
        setWaitSeconds(answer.retryAfterSeconds);
        await reload();
        return;
      }

      // The page may have been saved, or another tab may have moved on, so only the server knows the progress.
      if (answer.kind === 'problem') {
        await reload(problems[answer.problem]);
        return;
      }

      current = answer.status;
      next = 'continue';
      setStatus(current);
      if (current.phase === 'complete') return;
    }
  }

  const limited = waitSeconds === null ? null : `Spotify is limiting requests. Try again in ${duration(waitSeconds)}.`;
  const alert = problem ?? limited;
  const disabled = syncing || waitSeconds !== null;
  const unfinished = status?.phase === 'partial' || status?.phase === 'restartRequired';

  return (
    <section aria-label="Liked Songs sync">
      <h2>Liked Songs</h2>
      <div role="status">{status && (status.total === null ? 'Ready to sync' : `${status.stored} of ${status.total}`)}</div>
      {alert && <p role="alert">{alert}</p>}
      {status?.phase === 'partial' && (
        <p>A paused sync can resume where it stopped. Start over if you changed your likes while it was paused.</p>
      )}
      {status?.phase === 'restartRequired' && <p>The library changed during sync. Start over to read it again.</p>}
      {status?.phase === 'partial' && (
        <button type="button" disabled={disabled} onClick={() => void run('continue', status)}>
          Resume sync
        </button>
      )}
      {status && (
        <button type="button" disabled={disabled} onClick={() => void run('start', status)}>
          {unfinished ? 'Start over' : 'Sync Liked Songs'}
        </button>
      )}
    </section>
  );
}

function duration(seconds: number): string {
  if (seconds <= 60) return `${seconds} ${seconds === 1 ? 'second' : 'seconds'}`;

  return `${Math.ceil(seconds / 60)} minutes`;
}
