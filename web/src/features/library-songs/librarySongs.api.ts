export type Song = {
  spotifyTrackId: string;
  name: string;
  artistNames: string[];
  albumName: string;
  durationMs: number;
};

export type SongsAnswer = { kind: 'songs'; songs: Song[] } | { kind: 'signed-out' } | { kind: 'unavailable' };

/** The most songs the server returns at once. */
export const pageSize = 50;

/** Asks for the saved songs from `offset` on. Nothing is read from Spotify. */
export async function fetchSongs(offset: number, fetcher: typeof fetch = fetch): Promise<SongsAnswer> {
  try {
    const response = await fetcher(`/api/library/songs?offset=${offset}&limit=${pageSize}`, {
      cache: 'no-store',
      credentials: 'same-origin',
    });
    if (response.status === 401) return { kind: 'signed-out' };
    if (!response.ok) return { kind: 'unavailable' };

    return { kind: 'songs', songs: ((await response.json()) as { songs: Song[] }).songs };
  } catch {
    return { kind: 'unavailable' };
  }
}
