export type Session =
  | { signedIn: false; unavailable?: true }
  | {
      signedIn: true;
      name: string;
      /** Null when Spotify has no picture of the listener. */
      pictureUrl: string | null;
    };

const path = '/api/session';
const signedOut: Session = { signedIn: false };
const unavailable: Session = { signedIn: false, unavailable: true };

/**
 * Who is signed in, according to the server. When the server cannot tell (no answer, or its own error),
 * the session is unavailable; anything else unexpected counts as signed out.
 */
export async function fetchSession(fetcher: typeof fetch = fetch): Promise<Session> {
  try {
    const response = await fetcher(path, { cache: 'no-store', credentials: 'same-origin' });
    if (!response.ok) return response.status >= 500 ? unavailable : signedOut;
    // An unreadable answer is an odd answer, not a missing one.
    const body: unknown = await response.json().catch(() => null);
    if (typeof body === 'object' && body !== null && 'signedIn' in body && body.signedIn === true) {
      return { signedIn: true, name: textIn(body, 'name') ?? '', pictureUrl: textIn(body, 'pictureUrl') };
    }
    return signedOut;
  } catch {
    return unavailable;
  }
}

/** Ends the session in this browser. False when the server did not confirm it. */
export async function endSession(fetcher: typeof fetch = fetch): Promise<boolean> {
  try {
    const response = await fetcher(path, { method: 'DELETE', credentials: 'same-origin' });
    return response.status === 204;
  } catch {
    return false;
  }
}

function textIn(body: object, field: string): string | null {
  const value = (body as Record<string, unknown>)[field];
  return typeof value === 'string' ? value : null;
}
