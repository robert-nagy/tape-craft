import { useEffect, useId, useRef, useState } from 'react';
import { deleteMyData, type DeletionOutcome } from './deleteMyData.api';

const problems = {
  failed: 'Nothing was deleted. Please try again.',
  unknown:
    'We got no clear answer from TapeCraft, so we cannot tell whether your data was deleted. ' +
    'Reload the page: if you are still signed in, try again.',
};

const sessionEnded =
  'Your session had already ended. If you still want your data deleted, sign in again and choose “Delete my data”.';

type Props = {
  /** Called once the listener is signed out, with what to tell them. */
  onSignedOut: (notice: string) => void;
  remove?: () => Promise<DeletionOutcome>;
};

export function DeleteMyData({ onSignedOut, remove = deleteMyData }: Props) {
  const [confirming, setConfirming] = useState(false);
  const [deleting, setDeleting] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  const dialog = useRef<HTMLDialogElement>(null);
  // A ref, so that "close" sees the answer arrive even before the next render.
  const inFlight = useRef(false);
  const title = useId();
  const description = useId();

  // A modal dialog: it takes the focus, keeps it, and closes on Escape.
  useEffect(() => {
    if (confirming) dialog.current?.showModal();
  }, [confirming]);

  function ask() {
    setProblem(null);
    setConfirming(true);
  }

  // Closing returns the focus to the button that opened the dialog; "close" then removes it.
  const close = () => dialog.current?.close();

  // A browser may close the dialog although "cancel" was prevented (Chrome does on a second Escape).
  // The deletion cannot be called back, so the dialog opens again until the answer is in.
  function closed() {
    if (inFlight.current) dialog.current?.showModal();
    else setConfirming(false);
  }

  async function confirm() {
    inFlight.current = true;
    setDeleting(true);
    const outcome = await remove();
    inFlight.current = false;
    setDeleting(false);
    close();
    if (outcome === 'deleted') onSignedOut('Your data has been deleted.');
    else if (outcome === 'signed-out') onSignedOut(sessionEnded);
    else setProblem(problems[outcome]);
  }

  return (
    <>
      <p>
        <button type="button" onClick={ask}>
          Delete my data
        </button>
      </p>
      {problem && <p role="alert">{problem}</p>}
      {confirming && (
        <dialog
          ref={dialog}
          aria-labelledby={title}
          aria-describedby={description}
          onCancel={(event) => deleting && event.preventDefault()}
          onClose={closed}
        >
          <h2 id={title}>Delete your data?</h2>
          <p id={description}>
            TapeCraft will permanently delete your Spotify sign-in tokens, profile, cached Liked Songs, analysis
            results and playlist records, and sign you out. Playlists already saved in your Spotify account stay
            there.
          </p>
          {/* Cancel comes first, so that the dialog focuses it. */}
          <div className="actions">
            <button type="button" onClick={close} disabled={deleting}>
              Cancel
            </button>
            <button type="button" className="danger" onClick={confirm} disabled={deleting}>
              {deleting ? 'Deleting…' : 'Delete permanently'}
            </button>
          </div>
        </dialog>
      )}
    </>
  );
}
