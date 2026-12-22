import { useEffect, useRef, useState } from 'react';

type SyncStatus = { phase: 'idle' | 'partial' | 'restartRequired' | 'complete'; stored: number; total: number | null; revision: string };

export function LibrarySync({ onSignedOut }: { onSignedOut: (notice: string) => void }) {
  const [status, setStatus] = useState<SyncStatus | null>(null);
  const [busy, setBusy] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  const active = useRef(true);

  useEffect(() => {
    active.current = true;
    void fetch('/api/library/sync', { credentials: 'same-origin', cache: 'no-store' })
      .then(async response => {
        if (response.status === 401) onSignedOut('Sign in with Spotify again.');
        else if (response.ok && active.current) setStatus(await response.json() as SyncStatus);
        else if (active.current) setProblem('Library status is unavailable. Reload to try again.');
      }).catch(() => { if (active.current) setProblem('Library status is unavailable. Reload to try again.'); });
    return () => { active.current = false; };
  }, [onSignedOut]);

  async function run(action: 'start' | 'continue') {
    if (!status || busy) return;
    setBusy(true);
    setProblem(null);
    let next = status;
    try {
      while (active.current) {
        const response = await fetch('/api/library/sync', {
          method: 'POST', credentials: 'same-origin',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ action, revision: next.revision }),
        });
        if (response.status === 401) { onSignedOut('Sign in with Spotify again.'); return; }
        if (!response.ok) {
          setProblem(response.status === 409 ? 'The library changed. Reload to start again.' :
            response.status === 429 ? 'Spotify is limiting requests. Try again later.' : 'Sync stopped. Try again later.');
          return;
        }
        next = await response.json() as SyncStatus;
        if (active.current) setStatus(next);
        if (next.phase === 'complete') return;
        action = 'continue';
      }
    } catch { if (active.current) setProblem('Sync stopped. Reload to check progress.'); }
    finally { if (active.current) setBusy(false); }
  }

  return <section aria-label="Liked Songs sync">
    <h2>Liked Songs</h2>
    <div role="status">{status && (status.total === null ? 'Ready to sync' : `${status.stored} of ${status.total}`)}</div>
    {problem && <p role="alert">{problem}</p>}
    {status?.phase === 'partial' && <p>A paused sync can resume where it stopped. Start over if you changed your likes while it was paused.</p>}
    {status?.phase === 'restartRequired' && <p>The library changed during sync. Start over to read it again.</p>}
    {status?.phase === 'partial' && <button type="button" disabled={busy} onClick={() => void run('continue')}>Resume sync</button>}
    {status && <button type="button" disabled={busy} onClick={() => void run('start')}>
      {status.phase === 'partial' || status.phase === 'restartRequired' ? 'Start over' : 'Sync Liked Songs'}
    </button>}
  </section>;
}
