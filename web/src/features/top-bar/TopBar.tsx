import type { ReactNode } from 'react';

/** The app's name on the left, and what concerns the listener's account on the right. */
export function TopBar({ children }: { children?: ReactNode }) {
  return (
    <header className="top">
      <h1>
        <svg viewBox="96 148 320 216" aria-hidden="true">
          <rect x="96" y="148" width="320" height="216" rx="24" fill="#ffb454" />
          <rect x="128" y="180" width="256" height="112" rx="56" fill="#f4f1ea" />
          <circle cx="188" cy="236" r="32" fill="#1f1d2b" />
          <circle cx="324" cy="236" r="32" fill="#1f1d2b" />
          <path d="M168 364 192 316H320L344 364Z" fill="#1f1d2b" />
        </svg>
        TapeCraft
      </h1>
      {children}
    </header>
  );
}
