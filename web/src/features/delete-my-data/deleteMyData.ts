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
    // Only the app's own 500 says the deletion failed; a proxy's 502 or 504 says nothing about it.
    return response.status === 500 ? 'failed' : 'unknown';
  } catch {
    return 'unknown';
  }
}
