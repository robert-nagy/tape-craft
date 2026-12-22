import { useState } from 'react';
import { DeleteMyData } from './features/delete-my-data/DeleteMyData';
import { LogInLink } from './features/sign-in/LogInLink';
import { useSession } from './features/sign-in/useSession';
import { BlankTape } from './features/tape/BlankTape';
import { ProfileMenu } from './features/top-bar/ProfileMenu';
import { TopBar } from './features/top-bar/TopBar';
import { LibraryScreen } from './LibraryScreen';
import { Toast } from './Toast';

/** Decides which screen to show: the listener's library, or what TapeCraft is to someone logged out. */
export function App() {
  const { session, confirmation, problem, sessionEnded, dataDeleted, logOut, closeConfirmation } = useSession();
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
        {problem && (
          <p role="alert" className="message">
            {problem}
          </p>
        )}
        {session?.signedIn && (
          <>
            <DeleteMyData open={deleting} onClose={() => setDeleting(false)} onDeleted={dataDeleted} onSignedOut={sessionEnded} />
            <LibraryScreen onSignedOut={sessionEnded} />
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
      <Toast text={confirmation} onClose={closeConfirmation} />
    </>
  );
}
