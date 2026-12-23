import { useEffect, useRef, useState } from 'react';
import { sessionEnded } from '../../problem';
import { fetchSongs, pageSize, type Song } from './librarySongs.api';

/** Long enough to skip the pages that a fast scroll only passes. */
const settleMs = 50;

type Options = {
  /** The songs in view, as positions from `first` up to but not including `end`. */
  first: number;
  end: number;
  onSignedOut: (notice: string) => void;
  load?: (offset: number) => ReturnType<typeof fetchSongs>;
};

/** Loads the pages in view that are not there yet, and keeps every page it has loaded. */
export function useSongPages({ first, end, onSignedOut, load = fetchSongs }: Options) {
  const [pages, setPages] = useState<ReadonlyMap<number, Song[]>>(new Map());
  const [failed, setFailed] = useState(false);
  const loading = useRef(new Set<number>());
  const mounted = useRef(true);

  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  const firstPage = Math.floor(first / pageSize);
  const endPage = Math.ceil(end / pageSize);

  useEffect(() => {
    // After a failure nothing is asked for until the listener wants to try again.
    if (failed) return;

    const timer = setTimeout(() => {
      for (let page = firstPage; page < endPage; page++) {
        if (!pages.has(page) && !loading.current.has(page)) void loadPage(page);
      }
    }, settleMs);
    return () => clearTimeout(timer);
  }, [firstPage, endPage, failed, pages]);

  async function loadPage(page: number) {
    loading.current.add(page);
    const answer = await load(page * pageSize);
    loading.current.delete(page);
    if (!mounted.current) return;

    if (answer.kind === 'signed-out') onSignedOut(sessionEnded);
    else if (answer.kind === 'unavailable') setFailed(true);
    else setPages((known) => new Map(known).set(page, answer.songs));
  }

  return {
    songAt: (position: number) => pages.get(Math.floor(position / pageSize))?.[position % pageSize],
    failed,
    retry: () => setFailed(false),
  };
}
