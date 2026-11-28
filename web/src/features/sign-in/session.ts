export type Session = { signedIn: false; unavailable?: true } | { signedIn: true; name: string };

const signedOut: Session = { signedIn: false };
const unavailable: Session = { signedIn: false, unavailable: true };

/**
 * Who is signed in, according to the server. When the server cannot tell (no answer, or its own error),
 * the session is unavailable; anything else unexpected counts as signed out.
 */
export async function fetchSession(fetcher: typeof fetch = fetch): Promise<Session> {
  try {
    const response = await fetcher('/api/session', { cache: 'no-store', credentials: 'same-origin' });
    if (!response.ok) return response.status >= 500 ? unavailable : signedOut;
    const body: unknown = await response.json();
    if (typeof body === 'object' && body !== null && 'signedIn' in body && body.signedIn === true) {
      const name = 'name' in body && typeof body.name === 'string' ? body.name : '';
      return { signedIn: true, name };
    }
    return signedOut;
  } catch {
    return unavailable;
  }
}
