import { useEffect, useRef } from 'react';

/**
 * A ref for the button that matters most right now. When a sync starts or ends, the pressed button may go away and
 * take the focus with it; this one gets it then.
 */
export function useMainButton(running: boolean) {
  const button = useRef<HTMLButtonElement>(null);
  const wasRunning = useRef(running);

  useEffect(() => {
    if (wasRunning.current === running) return;

    wasRunning.current = running;
    if (document.activeElement === document.body) button.current?.focus();
  }, [running]);

  return button;
}
