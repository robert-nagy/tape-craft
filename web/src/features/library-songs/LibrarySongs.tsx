import { Fragment, useEffect, useRef, useState } from 'react';
import type { fetchSongs } from './librarySongs.api';
import { SongRow } from './SongRow';
import { useSongPages } from './useSongPages';
import { useVisibleRows } from './useVisibleRows';

/** In pixels. Matches the height of `.songs td` in styles.css. */
const rowHeight = 56;

type Props = {
  /** How many songs are saved. It may grow while the list shows. */
  total: number;
  /** How much of the library is synced, from 0 to 1. */
  progress: number;
  /** Whether more songs are on their way. */
  arriving: boolean;
  /** Called when the session has ended, with what to tell the listener. */
  onSignedOut: (notice: string) => void;
  load?: (offset: number) => ReturnType<typeof fetchSongs>;
};

/** The saved songs in Spotify's order. Only the rows in view are on the page, so that long lists stay fast. */
export function LibrarySongs({ total, progress, arriving, onSignedOut, load }: Props) {
  const { first, end, onScroll } = useVisibleRows(total, rowHeight);
  const { songAt, failed, retry } = useSongPages({ first, end, onSignedOut, load });
  // The row with the focus stays on the page, or scrolling with the keyboard would lose its place.
  const [focused, setFocused] = useState<number | null>(null);

  // Songs that were there before this sync went on are not marked as new.
  const settled = useRef(total);
  useEffect(() => {
    if (!arriving) settled.current = total;
  }, [arriving, total]);

  const rows = Array.from({ length: end - first }, (_, index) => first + index);
  if (focused !== null && focused < first) rows.unshift(focused);
  if (focused !== null && focused >= end) rows.push(focused);

  return (
    <section className="songs" aria-label="Your Liked Songs">
      <div className="stripe">
        <i style={{ width: `${progress * 100}%` }} />
      </div>
      <div className="scroll" tabIndex={0} role="region" aria-label="List of songs" onScroll={onScroll}>
        <table aria-rowcount={total + 1}>
          <thead>
            <tr aria-rowindex={1}>
              <th className="position">#</th>
              <th>Song</th>
              <th className="album">Album</th>
              <th className="length">Length</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((position, index) => (
              <Fragment key={position}>
                <Gap rows={position - (index === 0 ? 0 : rows[index - 1]! + 1)} />
                <SongRow position={position} song={songAt(position)} isNew={arriving && position >= settled.current} onFocus={setFocused} />
              </Fragment>
            ))}
            <Gap rows={total - ((rows.at(-1) ?? -1) + 1)} />
          </tbody>
        </table>
        {arriving && <p className="more">Getting more songs…</p>}
      </div>
      {failed && (
        <p role="alert">
          Some songs could not be loaded.{' '}
          <button type="button" onClick={retry}>
            Try again
          </button>
        </p>
      )}
      <p className="source">
        Songs from <img src="/spotify-logo-black.svg" alt="Spotify" width={88} height={24} />
      </p>
    </section>
  );
}

/** Takes the place of rows that are not on the page. */
function Gap({ rows }: { rows: number }) {
  if (rows <= 0) return null;

  return (
    <tr aria-hidden="true" className="gap" style={{ height: rows * rowHeight }}>
      <td />
    </tr>
  );
}
