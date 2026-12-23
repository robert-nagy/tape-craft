import { useEffect, useRef, useState, type KeyboardEvent } from 'react';
import { Avatar } from './Avatar';

export type MenuAction = { label: string; run: () => void; dangerous?: boolean };

type Props = { name: string; pictureUrl: string | null; actions: MenuAction[] };

/** The listener's picture and name, which open a menu of account actions. */
export function ProfileMenu({ name, pictureUrl, actions }: Props) {
  const [open, setOpen] = useState(false);
  const whole = useRef<HTMLDivElement>(null);
  const button = useRef<HTMLButtonElement>(null);
  const items = useRef<(HTMLButtonElement | null)[]>([]);

  useEffect(() => {
    if (!open) return;

    items.current[0]?.focus();
    const closeOutside = (event: PointerEvent) => {
      if (!whole.current?.contains(event.target as Node)) setOpen(false);
    };
    document.addEventListener('pointerdown', closeOutside);
    return () => document.removeEventListener('pointerdown', closeOutside);
  }, [open]);

  function choose(action: MenuAction) {
    setOpen(false);
    // First, so that a dialog the action opens gives the focus back to this button.
    button.current?.focus();
    action.run();
  }

  function moveFocus(event: KeyboardEvent) {
    const last = actions.length - 1;
    const at = items.current.indexOf(document.activeElement as HTMLButtonElement);
    const targets: Record<string, number> = {
      ArrowDown: at === last ? 0 : at + 1,
      ArrowUp: at <= 0 ? last : at - 1,
      Home: 0,
      End: last,
    };

    if (event.key === 'Tab') {
      setOpen(false);
    } else if (event.key === 'Escape') {
      setOpen(false);
      button.current?.focus();
    } else if (Object.hasOwn(targets, event.key)) {
      event.preventDefault();
      items.current[targets[event.key]!]?.focus();
    }
  }

  return (
    <div className="profile" ref={whole}>
      <button
        type="button"
        ref={button}
        aria-haspopup="menu"
        aria-expanded={open}
        onClick={() => setOpen(!open)}
        onKeyDown={(event) => {
          if (event.key !== 'ArrowDown') return;
          event.preventDefault();
          setOpen(true);
        }}
      >
        <Avatar key={pictureUrl} name={name} pictureUrl={pictureUrl} />
        <span className="name">{name}</span>
        <svg className="chevron" viewBox="0 0 10 10" aria-hidden="true">
          <path d="M1 3l4 4 4-4" fill="none" stroke="currentColor" strokeWidth="1.8" />
        </svg>
      </button>
      {open && (
        <div role="menu" aria-label="Account" onKeyDown={moveFocus}>
          {actions.map((action, index) => (
            <button
              key={action.label}
              type="button"
              role="menuitem"
              tabIndex={-1}
              className={action.dangerous ? 'dangerous' : undefined}
              ref={(element) => {
                items.current[index] = element;
              }}
              onClick={() => choose(action)}
            >
              {action.label}
            </button>
          ))}
        </div>
      )}
    </div>
  );
}
