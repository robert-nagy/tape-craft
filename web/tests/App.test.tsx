// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, beforeAll, describe, expect, it, vi } from 'vitest';
import { App } from '../src/App';
import { endSession, fetchSession } from '../src/features/sign-in/session.api';

// jsdom has the element but not its methods; the browser behaviour is covered by the end-to-end tests.
beforeAll(() => {
  HTMLDialogElement.prototype.showModal = function () {
    this.open = true;
  };
  HTMLDialogElement.prototype.close = function () {
    this.open = false;
    this.dispatchEvent(new Event('close'));
  };
});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  window.history.replaceState(null, '', '/');
});

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } });
const answer = (body: unknown, status = 200) => vi.fn(async () => json(body, status));

const ada = { signedIn: true, name: 'Ada', pictureUrl: 'https://i.scdn.co/image/ada' };
const idle = { phase: 'idle', stored: 0, total: null, revision: 'r0' };

/** Opens the page; each route answers with a function, by method and path. */
async function open(session: unknown, routes: Record<string, () => Response> = {}) {
  const requests: string[] = [];
  vi.stubGlobal('fetch', async (path: string, options: RequestInit = {}) => {
    const request = `${options.method ?? 'GET'} ${path}`;
    requests.push(request);
    const all: Record<string, () => Response> = {
      'GET /api/session': () => (session === null ? json({}, 503) : json(session)),
      'GET /api/library/sync': () => json(idle),
      ...routes,
    };
    return all[request]?.() ?? json({}, 404);
  });
  render(<App />);
  await act(async () => {});
  return requests;
}

const click = (element: HTMLElement) => act(async () => void fireEvent.click(element));
const profile = () => screen.getByRole('button', { name: 'Ada' });
const topBar = () => within(screen.getByRole('banner'));

describe('session.api', () => {
  it('asks the server who is signed in, without caching', async () => {
    const fetcher = answer(ada);
    expect(await fetchSession(fetcher)).toEqual(ada);
    expect(fetcher).toHaveBeenCalledWith('/api/session', { cache: 'no-store', credentials: 'same-origin' });
  });

  it('knows a listener without a picture, as in a session from before there were any', async () => {
    expect(await fetchSession(answer({ ...ada, pictureUrl: null }))).toEqual({ ...ada, pictureUrl: null });
    expect(await fetchSession(answer({ signedIn: true, name: 'Ada' }))).toEqual({ ...ada, pictureUrl: null });
  });

  it('treats a refused or odd answer as signed out', async () => {
    expect(await fetchSession(answer(ada, 404))).toEqual({ signedIn: false });
    expect(await fetchSession(answer({ signedIn: 'yes' }))).toEqual({ signedIn: false });
    expect(await fetchSession(vi.fn(async () => new Response('<!doctype html>')))).toEqual({ signedIn: false });
  });

  it('does not call a listener signed out when the server cannot tell', async () => {
    const unknown = { signedIn: false, unavailable: true };
    expect(await fetchSession(answer(ada, 500))).toEqual(unknown);
    expect(await fetchSession(answer({}, 503))).toEqual(unknown);
    expect(await fetchSession(vi.fn(async () => Promise.reject(new TypeError('offline'))))).toEqual(unknown);
  });

  it('ends the session only when the server says so', async () => {
    const fetcher = vi.fn(async () => new Response(null, { status: 204 }));
    expect(await endSession(fetcher)).toBe(true);
    expect(fetcher).toHaveBeenCalledWith('/api/session', { method: 'DELETE', credentials: 'same-origin' });
    expect(await endSession(answer({}, 503))).toBe(false);
    expect(await endSession(vi.fn(async () => Promise.reject(new TypeError('offline'))))).toBe(false);
  });
});

describe('App, logged out', () => {
  it('AC-1: shows the name, a blank tape, and the login in the top bar and the page', async () => {
    await open({ signedIn: false });
    expect(topBar().getByRole('heading', { level: 1, name: 'TapeCraft' })).toBeDefined();
    expect(topBar().getByRole('link', { name: 'Log in with Spotify' }).getAttribute('href')).toBe('/auth/spotify/sign-in');
    expect(within(screen.getByRole('main')).getByRole('link', { name: 'Log in with Spotify' })).toBeDefined();
    expect(document.querySelector('main .tape')).not.toBeNull();
    expect(screen.queryByRole('alert')).toBeNull();
  });

  it('says that it cannot check the login, without calling the listener logged out', async () => {
    await open(null);
    expect(screen.getByRole('alert').textContent).toMatch(/cannot check your login/);
    expect(screen.queryByRole('link')).toBeNull();
  });

  it.each([
    ['denied', /cancelled on Spotify/],
    ['failed', /could not log you in/],
  ])('explains a login that was %s', async (code, text) => {
    window.history.replaceState(null, '', `/?signin=${code}`);
    await open({ signedIn: false });
    expect(screen.getByRole('alert').textContent).toMatch(text);
  });

  it('never shows text from the address bar', async () => {
    window.history.replaceState(null, '', '/?signin=%3Cb%3Eyou%20were%20hacked%3C%2Fb%3E');
    await open({ signedIn: false });
    expect(screen.queryByRole('alert')).toBeNull();
    expect(screen.queryByText(/hacked/)).toBeNull();
  });
});

describe('App, logged in', () => {
  it('AC-2, AC-5: shows the listener in the top bar and a blank tape to fill', async () => {
    const requests = await open(ada);
    expect(topBar().getByRole('button', { name: 'Ada' })).toBeDefined();
    expect(document.querySelector('header img')?.getAttribute('src')).toBe(ada.pictureUrl);
    expect(screen.getByRole('heading', { name: 'Your tape is blank' })).toBeDefined();
    expect(screen.getByRole('button', { name: 'Sync Liked Songs' })).toBeDefined();
    expect(screen.queryByRole('link', { name: 'Log in with Spotify' })).toBeNull();
    expect(requests).toEqual(['GET /api/session', 'GET /api/library/sync']);
  });

  it('AC-4: logs out, and says so', async () => {
    window.history.replaceState(null, '', '/?signin=failed');
    const requests = await open(ada, { 'DELETE /api/session': () => new Response(null, { status: 204 }) });
    await click(profile());
    await click(screen.getByRole('menuitem', { name: 'Log out' }));

    expect(requests).toContain('DELETE /api/session');
    expect(screen.getByRole('status').textContent).toBe('You are logged out.');
    expect(topBar().getByRole('link', { name: 'Log in with Spotify' })).toBeDefined();
    // An old error in the address bar must not reappear.
    expect(screen.queryByRole('alert')).toBeNull();

    await click(screen.getByRole('button', { name: 'Close message' }));
    expect(screen.getByRole('status').textContent).toBe('');
    expect(screen.queryByRole('alert')).toBeNull();
  });

  it('stays logged in and says so when logging out fails', async () => {
    await open(ada, { 'DELETE /api/session': () => json({}, 503) });
    await click(profile());
    await click(screen.getByRole('menuitem', { name: 'Log out' }));
    expect(screen.getByRole('alert').textContent).toMatch(/still logged in/);
    expect(profile()).toBeDefined();
  });

  it('AC-2: asks for confirmation before it deletes, and logs out afterwards', async () => {
    const requests = await open(ada, { 'DELETE /api/my-data': () => new Response(null, { status: 204 }) });
    await click(profile());
    await click(screen.getByRole('menuitem', { name: 'Delete my data' }));
    expect(screen.queryByRole('menu')).toBeNull();
    expect(screen.getByRole('dialog', { name: 'Delete your data?' })).toBeDefined();
    expect(requests).not.toContain('DELETE /api/my-data');

    await click(screen.getByRole('button', { name: 'Delete permanently' }));
    expect(screen.getByRole('status').textContent).toBe('Your data has been deleted.');
    expect(topBar().getByRole('link', { name: 'Log in with Spotify' })).toBeDefined();
  });

  it('shows the logged-out page when the session has ended meanwhile', async () => {
    await open(ada, { 'GET /api/library/sync': () => json({}, 401) });
    // It needs the listener to act, so it does not go away on its own.
    expect(screen.getByRole('alert').textContent).toMatch(/Log in with Spotify again/);
    expect(topBar().getByRole('link', { name: 'Log in with Spotify' })).toBeDefined();
  });
});
