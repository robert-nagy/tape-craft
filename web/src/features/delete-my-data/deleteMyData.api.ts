import { readProblemCode } from '../../problem';

/**
 * What became of a deletion: done, refused because the session had ended, failed with nothing deleted,
 * or unknown because the server gave no such answer.
 */
export type DeletionOutcome = 'deleted' | 'signed-out' | 'failed' | 'unknown';

/** Asks the server to delete everything it keeps about the signed-in listener. */
export async function deleteMyData(fetcher: typeof fetch = fetch): Promise<DeletionOutcome> {
  try {
    const response = await fetcher('/api/my-data', { method: 'DELETE', credentials: 'same-origin' });
    if (response.status === 204) return 'deleted';
    if (response.status === 401) return 'signed-out';
    // The app could not even check the session, so it deleted nothing. A proxy's 503 has no such code.
    if (response.status === 503 && (await readProblemCode(response)) === 'storage_unavailable') return 'failed';
    // The app answers 500 when it deleted nothing; a proxy's 502 or 504 says nothing about it.
    return response.status === 500 ? 'failed' : 'unknown';
  } catch {
    return 'unknown';
  }
}
