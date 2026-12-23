import { useState } from 'react';

type Props = { name: string; pictureUrl: string | null };

/** The listener's picture, or the first letter of their name when there is none or it cannot be loaded. */
export function Avatar({ name, pictureUrl }: Props) {
  const [broken, setBroken] = useState(false);

  // The name stands next to it, so neither needs to be read out.
  if (pictureUrl && !broken) return <img className="avatar" src={pictureUrl} alt="" onError={() => setBroken(true)} />;

  return (
    <span className="avatar" aria-hidden="true">
      {initialOf(name)}
    </span>
  );
}

/** Array.from keeps a letter whole that takes two UTF-16 units, such as an emoji. */
const initialOf = (name: string) => Array.from(name.trim())[0]?.toUpperCase() ?? '?';
