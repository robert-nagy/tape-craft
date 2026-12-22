import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { DeleteMyData } from './features/delete-my-data/DeleteMyData';
import { LibrarySync } from './features/library-sync/LibrarySync';
import { LandingPage } from './features/landing/LandingPage';
import { SignIn } from './features/sign-in/SignIn';
import { registerServiceWorker } from './registerServiceWorker';

const root = document.getElementById('root');
if (!root) throw new Error('The page has no #root element');

createRoot(root).render(
  <StrictMode>
    <LandingPage>
      <SignIn signedInActions={(endSession) => <><LibrarySync onSignedOut={endSession} /><DeleteMyData onSignedOut={endSession} /></>} />
    </LandingPage>
  </StrictMode>,
);

registerServiceWorker(navigator);
