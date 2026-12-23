import { LibrarySongs } from './features/library-songs/LibrarySongs';
import type { fetchSongs } from './features/library-songs/librarySongs.api';
import { SyncAnnouncement } from './features/library-sync/SyncAnnouncement';
import { SyncControls } from './features/library-sync/SyncControls';
import { syncSummary } from './features/library-sync/syncSummary';
import { useMainButton } from './features/library-sync/useMainButton';
import { useLibrarySync, type SyncRequests } from './features/library-sync/useLibrarySync';
import { BlankTape } from './features/tape/BlankTape';
import { Tape } from './features/tape/Tape';

type Props = SyncRequests & {
  /** Called when the session has ended, with what to tell the listener. */
  onSignedOut: (notice: string) => void;
  loadSongs?: typeof fetchSongs;
};

/** The listener's tape: blank, filling, stopped or full, with the songs on it. */
export function LibraryScreen({ onSignedOut, loadSongs, ...requests }: Props) {
  const sync = useLibrarySync({ onSignedOut, ...requests });
  const { status, running, message } = sync;
  const mainButton = useMainButton(running);
  const alert = message && (
    <p role="alert" className="message">
      {message}
    </p>
  );

  const blank = status === null || (!running && status.stored === 0 && status.phase !== 'restartRequired');
  if (blank) {
    return (
      <>
        <SyncAnnouncement sync={sync} />
        {alert}
        <BlankTape title={status && 'Your tape is blank'}>
          {status && (
            <>
              <p>
                {status.phase === 'complete'
                  ? 'Spotify has no Liked Songs for you yet. Like some there, then sync again.'
                  : 'Sync your Liked Songs from Spotify. They show up here as they arrive.'}
              </p>
              <button ref={mainButton} type="button" className="primary" aria-disabled={sync.waiting} onClick={sync.start}>
                Sync Liked Songs
              </button>
            </>
          )}
        </BlankTape>
      </>
    );
  }

  const { title, count } = syncSummary(status, running);
  const progress = status.total ? status.stored / status.total : 0;

  return (
    <>
      <SyncAnnouncement sync={sync} />
      <section className="now" aria-label="Liked Songs sync">
        <Tape progress={progress} pencil={running || status.phase !== 'complete' ? 'in' : 'out'} winding={running} />
        <div>
          <h2>{title}</h2>
          <p>{count}</p>
        </div>
        <SyncControls sync={sync} phase={status.phase} mainButton={mainButton} />
      </section>
      {alert}
      {!running && status.phase === 'partial' && (
        <p className="message">
          A stopped sync can resume where it left off. Start over if you changed your likes in the meantime.
        </p>
      )}
      {!running && status.phase === 'restartRequired' && (
        <p className="message">Your Liked Songs changed during the sync. Start over to read them again.</p>
      )}
      {/* The key empties the list whenever the songs shown so far may no longer be the saved ones. */}
      <LibrarySongs
        key={sync.reading}
        total={status.stored}
        progress={progress}
        arriving={running}
        onSignedOut={onSignedOut}
        load={loadSongs}
      />
    </>
  );
}
