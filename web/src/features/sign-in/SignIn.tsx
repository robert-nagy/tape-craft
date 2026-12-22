import { useEffect, useState, type ReactNode } from 'react';
import { fetchSession, type Session } from './session.api';

// Fixed messages only: the page never shows text taken from the address bar.
const messages: Record<string, string> = {
  denied: 'Sign-in was cancelled on Spotify. You can try again whenever you like.',
  failed: 'We could not sign you in with Spotify. Please try again.',
};

type Props = {
  loadSession?: () => Promise<Session>;
  search?: string;
  /** What a signed-in listener can do; an action can end the session, saying why. */
  signedInActions?: (endSession: (notice: string) => void) => ReactNode;
};

export function SignIn({ loadSession = fetchSession, search = window.location.search, signedInActions }: Props) {
  const [session, setSession] = useState<Session | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  // Asked once, when the page opens; sign-in and its errors arrive as a full page load.
  useEffect(() => {
    let current = true;
    loadSession().then((answer) => current && setSession(answer));
    return () => {
      current = false;
    };
  }, []);

  const code = new URLSearchParams(search).get('signin');
  const message = code !== null && Object.hasOwn(messages, code) ? messages[code] : null;

  function endSession(why: string) {
    setNotice(why);
    setSession({ signedIn: false });
  }

  return (
    <section aria-label="Spotify account">
      {message && session?.signedIn !== true && !notice && <p role="alert">{message}</p>}
      {/* Always present, so that screen readers announce a notice that appears in it. */}
      <div role="status">{notice && <p>{notice}</p>}</div>
      {session?.signedIn === true && (
        <>
          <p>Signed in as {session.name}</p>
          {signedInActions?.(endSession)}
        </>
      )}
      {session?.signedIn === false && session.unavailable && (
        <p role="alert">TapeCraft cannot check your sign-in right now. Reload the page in a moment.</p>
      )}
      {session?.signedIn === false && !session.unavailable && (
        <a className="button" href="/auth/spotify/sign-in">
          Sign in with Spotify
        </a>
      )}
    </section>
  );
}
