import { useId } from 'react';

/** Where each repeat of the three visible sides starts; one is out of sight, to roll in. */
const sides = [-37, -13, 11];

/**
 * A pencil in the hole of the right-hand hub, as when winding a cassette by hand. Its sides roll past at the
 * speed the hub turns, so that it seems to turn around its own length.
 */
export function Pencil() {
  const id = useId();
  const [body, depth] = [`${id}body`, `${id}depth`];

  return (
    <>
      <defs>
        <clipPath id={body}>
          <path d="M-7 -8.5L128 -13V13L-7 8.5A9 9 0 0 1 -7 -8.5Z" />
        </clipPath>
        <linearGradient id={depth} gradientUnits="userSpaceOnUse" x1="-9" y1="0" x2="19" y2="0">
          <stop offset="0" stopColor="#14121b" />
          <stop offset=".35" stopColor="#14121b" stopOpacity=".75" />
          <stop offset="1" stopColor="#14121b" stopOpacity="0" />
        </linearGradient>
      </defs>
      <g className="pencil">
        <g transform="translate(216 90) rotate(-40)">
          <path d="M17 -5L128 -4V20L15 13Z" fill="#14121b" opacity=".22" />
          <g clipPath={`url(#${body})`}>
            <g className="sides">
              {sides.map((y) => (
                <g key={y}>
                  <rect x="-16" y={y} width="146" height="8.2" fill="#ff8468" />
                  <rect x="-16" y={y + 8} width="146" height="8.2" fill="#e8644a" />
                  <rect x="-16" y={y + 16} width="146" height="8.2" fill="#b9432f" />
                </g>
              ))}
            </g>
            {/* The tip fades into the dark of the hole. */}
            <rect x="-16" y="-14" width="36" height="28" fill={`url(#${depth})`} />
          </g>
          <path d="M128 -13h14v26h-14z" fill="#c9c4d4" />
          <path d="M132.5 -13v26M137.5 -13v26" stroke="#8d879c" strokeWidth="1.5" />
          <path d="M142-13h11a9 9 0 0 1 9 9v8a9 9 0 0 1-9 9h-11z" fill="#f2a7a0" />
        </g>
      </g>
    </>
  );
}
