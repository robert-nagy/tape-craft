import { useId } from 'react';
import { Pencil } from './Pencil';

const left = 104;
const right = 216;
/** The radius of the tape on a reel, from empty to full. */
const emptyReel = 32;
const fullReel = 50;

type Props = {
  /** How much of the tape has moved to the right-hand reel, from 0 to 1. */
  progress: number;
  /** Whether a pencil is in the right-hand hub or taken out. Left out, the drawing has no room for one. */
  pencil?: 'in' | 'out';
  /** Whether the pencil turns the reels. */
  winding?: boolean;
};

/** A cassette. It is decoration: the progress always stands next to it as text. */
export function Tape({ progress, pencil, winding = false }: Props) {
  const window = useId();
  const moved = (fullReel - emptyReel) * Math.min(1, Math.max(0, progress));

  // The room for the pencil stays when it is out, so that the cassette keeps its size.
  return (
    <svg className={winding ? 'tape winding' : 'tape'} viewBox={pencil ? '0 -32 352 238' : '0 0 320 206'} aria-hidden="true">
      <rect y="6" width="320" height="200" rx="16" fill="#c97f24" />
      <rect width="320" height="200" rx="16" fill="#ffb454" />
      <rect x="22" y="20" width="276" height="128" rx="9" fill="#f4f1ea" />
      <path d="M22 46h276M22 38h276" stroke="#e8644a" strokeWidth="3" />
      <rect x="56" y="54" width="208" height="72" rx="36" fill="#1f1d2b" />
      <clipPath id={window}>
        <rect x="56" y="54" width="208" height="72" rx="36" />
      </clipPath>
      <g clipPath={`url(#${window})`}>
        <Reel x={left} radius={fullReel - moved} />
        <Reel x={right} radius={emptyReel + moved} />
      </g>
      <path d="M66 200l16-40h156l16 40z" fill="#e39a3a" />
      <g fill="#1f1d2b">
        <circle cx={left} cy="182" r="5" />
        <circle cx={right} cy="182" r="5" />
        <circle cx="14" cy="14" r="3.5" />
        <circle cx="306" cy="14" r="3.5" />
        <circle cx="14" cy="186" r="3.5" />
        <circle cx="306" cy="186" r="3.5" />
      </g>
      {pencil && (
        <g className={`pencil-place ${pencil}`}>
          <Pencil />
        </g>
      )}
    </svg>
  );
}

const everyDegrees = (step: number) => Array.from({ length: 360 / step }, (_, index) => index * step);

/** The tape wound on a hub, whose hole has teeth that a pencil fits into. */
function Reel({ x, radius }: { x: number; radius: number }) {
  return (
    <g className="reel">
      <circle className="wound" cx={x} cy="90" r={radius} fill="#4a3428" />
      <circle className="wound" cx={x} cy="90" r={radius - 4} fill="none" stroke="#5d4435" strokeWidth="1" />
      <circle cx={x} cy="90" r="27" fill="#f4f1ea" />
      {everyDegrees(30).map((angle) => (
        <circle key={angle} cx={x} cy="67.5" r="1.6" fill="#b9b4c6" transform={`rotate(${angle} ${x} 90)`} />
      ))}
      <circle cx={x} cy="90" r="17" fill="#14121b" />
      {everyDegrees(60).map((angle) => (
        <rect key={angle} x={x - 2.5} y="72" width="5" height="7" rx="1" fill="#f4f1ea" transform={`rotate(${angle} ${x} 90)`} />
      ))}
    </g>
  );
}
