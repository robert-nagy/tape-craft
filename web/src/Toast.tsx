import { useEffect, useState } from 'react';

const shownForMs = 5_000;

type Props = {
  /** What to say; null when there is nothing. */
  text: string | null;
  onClose: () => void;
};

/** Confirms something at the bottom of the page. It goes away on its own, so it must not ask for anything. */
export function Toast({ text, onClose }: Props) {
  // Someone who points at it or has the focus in it may still be reading.
  const [held, setHeld] = useState(false);

  useEffect(() => {
    if (text === null || held) return;

    const timer = setTimeout(onClose, shownForMs);
    return () => clearTimeout(timer);
  }, [text, held]);

  function close() {
    // The toast goes away under the pointer, so nothing else would release it.
    setHeld(false);
    onClose();
  }

  // The outer element is always present, so that screen readers announce the text that appears in it.
  return (
    <div role="status" className="toast-place">
      {text !== null && (
        <div
          className="toast"
          onMouseEnter={() => setHeld(true)}
          onMouseLeave={() => setHeld(false)}
          onFocus={() => setHeld(true)}
          onBlur={() => setHeld(false)}
        >
          <span>{text}</span>
          <button type="button" aria-label="Close message" onClick={close}>
            <svg viewBox="0 0 12 12" aria-hidden="true">
              <path d="M2 2l8 8M10 2l-8 8" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" />
            </svg>
          </button>
        </div>
      )}
    </div>
  );
}
