/** The `code` of an error answer from TapeCraft, or null when the answer came from something else, such as a proxy. */
export async function readProblemCode(response: Response): Promise<string | null> {
  const body: unknown = await response.json().catch(() => null);
  return typeof body === 'object' && body !== null && 'code' in body && typeof body.code === 'string' ? body.code : null;
}

/** What to tell a listener whose session ended while they used the page. */
export const sessionEnded = 'Your session has ended. Log in with Spotify again.';
