import { useEffect, useState } from 'react';
import { endSession as requestLogOut, fetchSession, type Session } from './session.api';

// Fixed messages only: the page never shows text taken from the address bar.
const logInProblems: Record<string, string> = {
  denied: 'Login was cancelled on Spotify. You can try again whenever you like.',
  failed: 'We could not log you in with Spotify. Please try again.',
};
const unavailable = 'TapeCraft cannot check your login right now. Reload the page in a moment.';
const logOutFailed = 'You are still logged in, because TapeCraft did not answer. Try again in a moment.';

/** Who is logged in, what to tell them about it, and how to end it. */
export function useSession() {
  // Null until the server has answered.
  const [session, setSession] = useState<Session | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [failure, setFailure] = useState<string | null>(null);

  // Asked once, when the page opens; logging in and its errors arrive as a full page load.
  useEffect(() => {
    let current = true;
    void fetchSession().then((answer) => current && setSession(answer));
    return () => {
      current = false;
    };
  }, []);

  /** Shows the page logged out, saying why. */
  function endSession(why: string) {
    setNotice(why);
    setFailure(null);
    setSession({ signedIn: false });
  }

  async function logOut() {
    setFailure(null);
    if (await requestLogOut()) endSession('You are logged out.');
    else setFailure(logOutFailed);
  }

  return { session, notice, problem: failure ?? problemWith(session, notice), endSession, logOut };
}

function problemWith(session: Session | null, notice: string | null): string | null {
  if (session === null || session.signedIn) return null;
  if (session.unavailable) return unavailable;
  // An old error in the address bar must not reappear once the listener is logged out.
  if (notice) return null;

  const code = new URLSearchParams(window.location.search).get('signin');
  return code !== null && Object.hasOwn(logInProblems, code) ? (logInProblems[code] ?? null) : null;
}
