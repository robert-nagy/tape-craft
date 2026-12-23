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
  // What the listener asked for and got.
  const [confirmation, setConfirmation] = useState<string | null>(null);
  // What went wrong since the page opened; null when nothing did.
  const [failure, setFailure] = useState<string | null>(null);
  // An old login error in the address bar says nothing about a session that ended since.
  const [hasEnded, setHasEnded] = useState(false);

  // Asked once, when the page opens; logging in and its errors arrive as a full page load.
  useEffect(() => {
    let current = true;
    void fetchSession().then((answer) => current && setSession(answer));
    return () => {
      current = false;
    };
  }, []);

  function end(outcome: { confirmation?: string; failure?: string }) {
    setConfirmation(outcome.confirmation ?? null);
    setFailure(outcome.failure ?? null);
    setHasEnded(true);
    setSession({ signedIn: false });
  }

  async function logOut() {
    setFailure(null);
    if (await requestLogOut()) end({ confirmation: 'You are logged out.' });
    else setFailure(logOutFailed);
  }

  return {
    session,
    confirmation,
    problem: failure ?? (hasEnded ? null : problemWith(session)),
    /** Shows the page logged out, saying why until the listener logs in again. */
    sessionEnded: (why: string) => end({ failure: why }),
    dataDeleted: () => end({ confirmation: 'Your data has been deleted.' }),
    logOut,
    closeConfirmation: () => setConfirmation(null),
  };
}

function problemWith(session: Session | null): string | null {
  if (session === null || session.signedIn) return null;
  if (session.unavailable) return unavailable;

  const code = new URLSearchParams(window.location.search).get('signin');
  return code !== null && Object.hasOwn(logInProblems, code) ? (logInProblems[code] ?? null) : null;
}
