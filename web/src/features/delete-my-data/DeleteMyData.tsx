import { useEffect, useId, useRef, useState } from 'react';
import { deleteMyData, type DeletionOutcome } from './deleteMyData.api';

const problems = {
  failed: 'Nothing was deleted. Please try again.',
  unknown:
    'We got no clear answer from TapeCraft, so we cannot tell whether your data was deleted. ' +
    'Reload the page: if you are still logged in, try again.',
};

const sessionEnded =
  'Your session had already ended. If you still want your data deleted, log in again and choose “Delete my data”.';

type Props = {
  /** Whether to ask the listener to confirm. */
  open: boolean;
  /** Called when the dialog has closed. */
  onClose: () => void;
  /** Called once everything is deleted, which also ended the session. */
  onDeleted: () => void;
  /** Called when the session had already ended, with what to tell the listener. */
  onSignedOut: (notice: string) => void;
  remove?: () => Promise<DeletionOutcome>;
};

/** Asks for confirmation, deletes the listener's data, and says what became of it. */
export function DeleteMyData({ open, onClose, onDeleted, onSignedOut, remove = deleteMyData }: Props) {
  const [deleting, setDeleting] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  const dialog = useRef<HTMLDialogElement>(null);
  // A ref, so that "close" sees the answer arrive even before the next render.
  const inFlight = useRef(false);
  const title = useId();
  const description = useId();

  // A modal dialog: it takes the focus, keeps it, and closes on Escape.
  useEffect(() => {
    if (!open) return;

    setProblem(null);
    dialog.current?.showModal();
  }, [open]);

  // Closing returns the focus to where it was before the dialog opened; "close" then removes it.
  const close = () => dialog.current?.close();

  // A browser may close the dialog although "cancel" was prevented (Chrome does on a second Escape).
  // The deletion cannot be called back, so the dialog opens again until the answer is in.
  function closed() {
    if (inFlight.current) dialog.current?.showModal();
    else onClose();
  }

  async function confirm() {
    inFlight.current = true;
    setDeleting(true);
    const outcome = await remove();
    inFlight.current = false;
    setDeleting(false);
    close();
    if (outcome === 'deleted') onDeleted();
    else if (outcome === 'signed-out') onSignedOut(sessionEnded);
    else setProblem(problems[outcome]);
  }

  return (
    <>
      {problem && (
        <p role="alert" className="message">
          {problem}
        </p>
      )}
      {open && (
        <dialog
          ref={dialog}
          aria-labelledby={title}
          aria-describedby={description}
          onCancel={(event) => deleting && event.preventDefault()}
          onClose={closed}
        >
          <h2 id={title}>Delete your data?</h2>
          <p id={description}>
            TapeCraft will permanently delete your Spotify login tokens, profile, cached Liked Songs, analysis
            results and playlist records, and log you out. Playlists already saved in your Spotify account stay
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
