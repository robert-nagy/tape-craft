import { useState } from 'react';
import { DeleteMyData } from './features/delete-my-data/DeleteMyData';
import { LogInLink } from './features/sign-in/LogInLink';
import { useSession } from './features/sign-in/useSession';
import { BlankTape } from './features/tape/BlankTape';
import { ProfileMenu } from './features/top-bar/ProfileMenu';
import { TopBar } from './features/top-bar/TopBar';
import { LibraryScreen } from './LibraryScreen';

/** Decides which screen to show: the listener's library, or what TapeCraft is to someone logged out. */
export function App() {
  const { session, notice, problem, endSession, logOut } = useSession();
  const [deleting, setDeleting] = useState(false);
  const loggedOut = session?.signedIn === false && !session.unavailable;

  return (
    <>
      <TopBar>
        {loggedOut && <LogInLink />}
        {session?.signedIn && (
          <ProfileMenu
            name={session.name}
            pictureUrl={session.pictureUrl}
            actions={[
              { label: 'Log out', run: () => void logOut() },
              { label: 'Delete my data', run: () => setDeleting(true), dangerous: true },
            ]}
          />
        )}
      </TopBar>
      <main>
        {/* Always present, so that screen readers announce a notice that appears in it. */}
        <div role="status" className="message">
          {notice && <p>{notice}</p>}
        </div>
        {problem && (
          <p role="alert" className="message">
            {problem}
          </p>
        )}
        {session?.signedIn && (
          <>
            <DeleteMyData open={deleting} onClose={() => setDeleting(false)} onSignedOut={endSession} />
            <LibraryScreen onSignedOut={endSession} />
          </>
        )}
        {!session?.signedIn && (
          <BlankTape title={loggedOut ? 'Your Liked Songs, crafted into playlists' : null}>
            {loggedOut && (
              <>
                <p>Log in with Spotify to bring in the songs you love.</p>
                <LogInLink />
              </>
            )}
          </BlankTape>
        )}
      </main>
    </>
  );
}
