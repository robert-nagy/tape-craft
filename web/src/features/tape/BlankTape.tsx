import type { ReactNode } from 'react';
import { Tape } from './Tape';

/** A large, blank cassette with a title and what to do next. */
export function BlankTape({ title, children }: { title: string | null; children?: ReactNode }) {
  return (
    <section className="blank">
      <Tape progress={0} />
      {title && <h2>{title}</h2>}
      {children}
    </section>
  );
}
