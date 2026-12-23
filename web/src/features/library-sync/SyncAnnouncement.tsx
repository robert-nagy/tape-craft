import { useEffect, useState } from 'react';
import { syncSummary } from './syncSummary';
import type { LibrarySync } from './useLibrarySync';

/**
 * Tells screen readers how a sync goes: when it starts, at every ten percent, and how it ends. Every page would be
 * too much to listen to.
 */
export function SyncAnnouncement({ sync }: { sync: LibrarySync }) {
  const { status, running } = sync;
  // Nothing is announced about a sync that ran before the page was opened.
  const [started, setStarted] = useState(false);
  useEffect(() => {
    if (running) setStarted(true);
  }, [running]);

  return (
    <div role="status" className="visually-hidden">
      {started && status && announcement(status, running)}
    </div>
  );
}

function announcement(status: NonNullable<LibrarySync['status']>, running: boolean): string {
  if (running) {
    const tenths = status.total ? Math.floor((status.stored / status.total) * 10) : 0;
    return tenths === 0 ? 'Sync started.' : `${tenths * 10} percent synced.`;
  }

  const { title, count } = syncSummary(status, running);
  return `${title}: ${count}.`;
}
