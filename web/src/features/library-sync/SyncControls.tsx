import { useEffect, useRef } from 'react';
import type { SyncPhase } from './librarySync.api';
import type { LibrarySync } from './useLibrarySync';

/** Stops, resumes or repeats a sync. */
export function SyncControls({ sync, phase }: { sync: LibrarySync; phase: SyncPhase }) {
  const { running, stopping, waiting, start, resume, stop } = sync;
  const main = useRef<HTMLButtonElement>(null);

  // The button that started the sync went away with the blank tape, and the focus with it.
  useEffect(() => {
    if (running && document.activeElement === document.body) main.current?.focus();
  }, []);

  if (running) {
    return (
      <div className="actions">
        {/* Not disabled while stopping, because a disabled button loses the focus. */}
        <button key="main" ref={main} type="button" aria-disabled={stopping} onClick={() => !stopping && stop()}>
          {stopping ? 'Stopping…' : 'Stop'}
        </button>
      </div>
    );
  }

  return (
    <div className="actions">
      {phase === 'partial' && (
        <button key="main" ref={main} type="button" className="primary" disabled={waiting} onClick={resume}>
          Resume
        </button>
      )}
      <button
        key={phase === 'partial' ? 'again' : 'main'}
        type="button"
        className={phase === 'restartRequired' ? 'primary' : undefined}
        disabled={waiting}
        onClick={start}
      >
        {phase === 'complete' ? 'Sync again' : 'Start over'}
      </button>
    </div>
  );
}
