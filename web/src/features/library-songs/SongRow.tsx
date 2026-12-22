import { memo } from 'react';
import type { Song } from './librarySongs.api';

type Props = {
  /** The song's place in Liked Songs, from 0. */
  position: number;
  /** Undefined until its page is loaded. */
  song: Song | undefined;
  /** Whether the song has just been synced. */
  isNew: boolean;
  /** Tells which row has the focus; null when it leaves. */
  onFocus: (position: number | null) => void;
};

export const SongRow = memo(function SongRow({ position, song, isNew, onFocus }: Props) {
  // The first row of the table is its header.
  const row = { 'aria-rowindex': position + 2, onFocus: () => onFocus(position), onBlur: () => onFocus(null) };

  if (!song) {
    return (
      <tr {...row} aria-busy="true">
        <td className="position">{position + 1}</td>
        <td>…</td>
        <td className="album" />
        <td className="length" />
      </tr>
    );
  }

  const artists = song.artistNames.join(', ');

  // Long texts are shortened, so each also has its full text as a tooltip.
  return (
    <tr {...row} className={isNew ? 'new' : undefined}>
      <td className="position">{position + 1}</td>
      <td>
        <a
          href={`https://open.spotify.com/track/${encodeURIComponent(song.spotifyTrackId)}`}
          target="_blank"
          rel="noreferrer"
          title={`${song.name} (opens in Spotify)`}
        >
          {song.name}
        </a>
        <span title={artists}>{artists}</span>
      </td>
      <td className="album" title={song.albumName}>
        {song.albumName}
      </td>
      <td className="length">{length(song.durationMs)}</td>
    </tr>
  );
});

/** Minutes and seconds, as in 3:07. */
function length(durationMs: number): string {
  const seconds = Math.round(durationMs / 1000);
  return `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, '0')}`;
}
