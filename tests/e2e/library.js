const song = (position) => ({
  spotifyTrackId: `id${position}`,
  name: position % 7 === 2 ? `Song ${position + 1} with a name that is far too long for any phone to show in full` : `Song ${position + 1}`,
  artistNames: ['Ada Example', 'Bob'],
  albumName: `Album ${position + 1}`,
  durationMs: 187_000,
});

/**
 * Answers the page's requests as TapeCraft would for the listener Ada, with a library of `total` made-up songs.
 * Logging in needs a Spotify account and a database, which the integration tests cover from the server's side.
 */
export async function stubLibrary(page, { total, stored = 0, pictureUrl = null }) {
  const library = { signedIn: true, stored, revision: 0, syncs: [], offsets: [], hold: null };
  const status = () => ({
    phase: library.stored === 0 ? 'idle' : library.stored === total ? 'complete' : 'partial',
    stored: library.stored,
    total: library.stored === 0 ? null : total,
    revision: `00000000-0000-0000-0000-${String(library.revision).padStart(12, '0')}`,
  });

  await page.route('**/api/session', (route) => {
    if (route.request().method() === 'DELETE') {
      library.signedIn = false;
      return route.fulfill({ status: 204 });
    }
    return route.fulfill({ json: library.signedIn ? { signedIn: true, name: 'Ada', pictureUrl } : { signedIn: false } });
  });
  await page.route('**/api/library/sync', async (route) => {
    if (route.request().method() === 'GET') return route.fulfill({ json: status() });

    const { action } = route.request().postDataJSON();
    library.syncs.push(action);
    await library.hold;
    library.stored = Math.min(total, (action === 'start' ? 0 : library.stored) + 50);
    library.revision++;
    return route.fulfill({ json: status() });
  });
  await page.route('**/api/library/songs?**', (route) => {
    const offset = Number(new URL(route.request().url()).searchParams.get('offset'));
    library.offsets.push(offset);
    const count = Math.max(0, Math.min(50, library.stored - offset));
    return route.fulfill({ json: { total: library.stored, songs: Array.from({ length: count }, (_, index) => song(offset + index)) } });
  });

  /** Holds the next pages back until the returned function is called. */
  library.pause = () => {
    let release;
    library.hold = new Promise((resolve) => (release = resolve));
    return () => {
      library.hold = null;
      release();
    };
  };
  return library;
}
