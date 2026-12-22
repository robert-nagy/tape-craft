import type { RefObject } from 'react';
import type { SyncPhase } from './librarySync.api';
import type { LibrarySync } from './useLibrarySync';

type Props = { sync: LibrarySync; phase: SyncPhase; mainButton: RefObject<HTMLButtonElement | null> };

/** Stops, resumes or repeats a sync. */
export function SyncControls({ sync, phase, mainButton }: Props) {
  const { running, stopping, waiting, start, resume, stop } = sync;

  if (running) {
    return (
      <div className="actions">
        {/* None of these is ever disabled, only marked so, because a disabled button loses the focus. */}
        <button key="main" ref={mainButton} type="button" aria-disabled={stopping} onClick={() => !stopping && stop()}>
          {stopping ? 'Stopping…' : 'Stop'}
        </button>
      </div>
    );
  }

  return (
    <div className="actions">
      {phase === 'partial' && (
        <button key="main" ref={mainButton} type="button" className="primary" aria-disabled={waiting} onClick={resume}>
          Resume
        </button>
      )}
      <button
        key={phase === 'partial' ? 'again' : 'main'}
        ref={phase === 'partial' ? undefined : mainButton}
        type="button"
        className={phase === 'restartRequired' ? 'primary' : undefined}
        aria-disabled={waiting}
        onClick={start}
      >
        {phase === 'complete' ? 'Sync again' : 'Start over'}
      </button>
    </div>
  );
}
