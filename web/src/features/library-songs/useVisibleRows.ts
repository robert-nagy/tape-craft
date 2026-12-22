import { useEffect, useState, type UIEvent } from 'react';

/** Rows drawn above and below the visible ones, so that scrolling does not show gaps. */
const margin = 6;

/**
 * Which of `total` rows of a fixed height to draw. The list is never taller than the window, so the window's
 * height is enough to know how many rows can be in view.
 */
export function useVisibleRows(total: number, rowHeight: number) {
  const [top, setTop] = useState(0);
  const [windowHeight, setWindowHeight] = useState(window.innerHeight);

  useEffect(() => {
    const measure = () => setWindowHeight(window.innerHeight);
    window.addEventListener('resize', measure);
    return () => window.removeEventListener('resize', measure);
  }, []);

  return {
    first: Math.max(0, Math.min(top, total) - margin),
    end: Math.min(total, top + Math.ceil(windowHeight / rowHeight) + margin),
    // Whole rows only, so that most scroll events change nothing.
    onScroll: (event: UIEvent<HTMLElement>) => setTop(Math.floor(event.currentTarget.scrollTop / rowHeight)),
  };
}
