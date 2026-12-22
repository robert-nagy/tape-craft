import { useEffect, useRef, useState } from 'react';
import { sessionEnded } from '../../problem';
import { fetchSyncStatus, syncPage, type SyncAction, type SyncProblem, type SyncStatus } from './librarySync.api';

const unavailable = 'Library status is unavailable. Reload the page to try again.';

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

/** The requests a sync makes; tests replace them. */
export type SyncRequests = {
  load?: () => ReturnType<typeof fetchSyncStatus>;
  sync?: (action: SyncAction, revision: string) => ReturnType<typeof syncPage>;
};

type Options = SyncRequests & {
  /** Called when the session has ended, with what to tell the listener. */
  onSignedOut: (notice: string) => void;
};

export type LibrarySync = ReturnType<typeof useLibrarySync>;

/** Syncs the library page by page while the listener lets it run, and knows how far it got. */
export function useLibrarySync({ onSignedOut, load = fetchSyncStatus, sync = syncPage }: Options) {
  // Null while the progress is unknown; nothing can be started from it then.
  const [status, setStatus] = useState<SyncStatus | null>(null);
  const [running, setRunning] = useState(false);
  const [stopping, setStopping] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  const [waitSeconds, setWaitSeconds] = useState<number | null>(null);
  // Counts how often the saved songs may have become others, so that a list of them can begin anew.
  const [reading, setReading] = useState(0);
  // The revision that the songs shown now belong to; null when they are gone.
  const shown = useRef<string | null>(null);
  const mounted = useRef(true);
  // A ref, so that the loop sees the wish while it waits for a page.
  const stopWanted = useRef(false);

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

    const revision = answer.kind === 'status' ? answer.status.revision : null;
    if (revision !== shown.current) setReading((count) => count + 1);
    shown.current = revision;
    setStatus(answer.kind === 'status' ? answer.status : null);
    setProblem(answer.kind === 'status' ? why : unavailable);
  }

  async function run(action: SyncAction, from: SyncStatus) {
    stopWanted.current = false;
    setStopping(false);
    setRunning(true);
    setProblem(null);
    await syncPages(action, from);
    if (mounted.current) setRunning(false);
  }

  /** Asks for one page after the other until the library is complete, a page is not saved, or a stop is wanted. */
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
      shown.current = current.revision;
      next = 'continue';
      setStatus(current);
      if (current.phase === 'complete' || stopWanted.current) return;
    }
  }

  const waiting = waitSeconds !== null;

  function start() {
    if (!status || waiting) return;

    // The tape is wound back at once; if the first page fails, the reloaded progress brings the songs back.
    setReading((count) => count + 1);
    shown.current = null;
    setStatus({ ...status, phase: 'partial', stored: 0, total: null });
    void run('start', status);
  }

  function resume() {
    if (status && !waiting) void run('continue', status);
  }

  /** Lets the page being read be saved, and asks for no further one. */
  function stop() {
    stopWanted.current = true;
    setStopping(true);
  }

  const limited = waitSeconds === null ? null : `Spotify is limiting requests. Try again in ${duration(waitSeconds)}.`;

  return { status, running, stopping, waiting, message: problem ?? limited, reading, start, resume, stop };
}

function duration(seconds: number): string {
  if (seconds <= 60) return `${seconds} ${seconds === 1 ? 'second' : 'seconds'}`;

  return `${Math.ceil(seconds / 60)} minutes`;
}
