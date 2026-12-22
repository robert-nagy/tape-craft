import type { SyncStatus } from './librarySync.api';

const number = new Intl.NumberFormat('en');

const songs = (count: number) => `${number.format(count)} ${count === 1 ? 'song' : 'songs'}`;

/** What the sync is doing, and how many songs it has, in words. */
export function syncSummary(status: SyncStatus, running: boolean): { title: string; count: string } {
  if (!running && status.phase === 'complete') return { title: 'All songs synced', count: songs(status.stored) };

  return {
    title: running ? 'Syncing your Liked Songs' : 'Sync stopped',
    count: status.total === null ? 'Asking Spotify for your songs…' : `${number.format(status.stored)} of ${songs(status.total)}`,
  };
}
