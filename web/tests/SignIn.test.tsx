// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { SignIn } from '../src/features/sign-in/SignIn';
import { fetchSession } from '../src/features/sign-in/session.api';

afterEach(cleanup);

const answer = (body: unknown, status = 200) =>
  vi.fn(async () => new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } }));

describe('fetchSession', () => {
  it('asks the server who is signed in, without caching', async () => {
    const fetcher = answer({ signedIn: true, name: 'Ada' });
    expect(await fetchSession(fetcher)).toEqual({ signedIn: true, name: 'Ada' });
    expect(fetcher).toHaveBeenCalledWith('/api/session', { cache: 'no-store', credentials: 'same-origin' });
  });

  it('treats a refused or odd answer as signed out', async () => {
    expect(await fetchSession(answer({ signedIn: true, name: 'Ada' }, 404))).toEqual({ signedIn: false });
    expect(await fetchSession(answer({ signedIn: 'yes' }))).toEqual({ signedIn: false });
    expect(await fetchSession(vi.fn(async () => new Response('<!doctype html>')))).toEqual({ signedIn: false });
  });

  it('does not call a listener signed out when the server cannot tell', async () => {
    const unknown = { signedIn: false, unavailable: true };
    expect(await fetchSession(answer({ signedIn: true, name: 'Ada' }, 500))).toEqual(unknown);
    expect(await fetchSession(answer({}, 503))).toEqual(unknown);
    expect(await fetchSession(vi.fn(async () => Promise.reject(new TypeError('offline'))))).toEqual(unknown);
  });
});

describe('SignIn', () => {
  it('offers to sign in with Spotify when signed out', async () => {
    render(<SignIn loadSession={async () => ({ signedIn: false })} search="" />);
    const link = await screen.findByRole('link', { name: 'Sign in with Spotify' });
    expect(link.getAttribute('href')).toBe('/auth/spotify/sign-in');
  });

  it('says that it cannot check the sign-in, without calling the listener signed out', async () => {
    render(<SignIn loadSession={async () => ({ signedIn: false, unavailable: true })} search="" />);
    expect((await screen.findByRole('alert')).textContent).toMatch(/cannot check your sign-in/);
    expect(screen.queryByRole('link', { name: 'Sign in with Spotify' })).toBeNull();
  });

  it('shows who is signed in', async () => {
    render(<SignIn loadSession={async () => ({ signedIn: true, name: 'Ada' })} search="" />);
    expect(await screen.findByText('Signed in as Ada')).toBeDefined();
    expect(screen.queryByRole('link', { name: 'Sign in with Spotify' })).toBeNull();
  });

  it('explains a sign-in the listener cancelled on Spotify', async () => {
    render(<SignIn loadSession={async () => ({ signedIn: false })} search="?signin=denied" />);
    expect((await screen.findByRole('alert')).textContent).toMatch(/cancelled/);
    expect(await screen.findByRole('link', { name: 'Sign in with Spotify' })).toBeDefined();
  });

  it('explains a sign-in that failed', async () => {
    render(<SignIn loadSession={async () => ({ signedIn: false })} search="?signin=failed" />);
    expect((await screen.findByRole('alert')).textContent).toMatch(/could not sign you in/);
  });

  it('never shows text from the address bar', async () => {
    render(<SignIn loadSession={async () => ({ signedIn: false })} search="?signin=%3Cb%3Eyou%20were%20hacked%3C%2Fb%3E" />);
    await screen.findByRole('link', { name: 'Sign in with Spotify' });
    expect(screen.queryByRole('alert')).toBeNull();
    expect(screen.queryByText(/hacked/)).toBeNull();
  });
});

describe('SignIn with actions for a signed-in listener', () => {
  const actions = (endSession: (notice: string) => void) => (
    <button type="button" onClick={() => endSession('Your data has been deleted.')}>
      End it
    </button>
  );

  it('AC-1: shows them to a signed-in listener', async () => {
    render(<SignIn loadSession={async () => ({ signedIn: true, name: 'Ada' })} search="" signedInActions={actions} />);
    expect(await screen.findByRole('button', { name: 'End it' })).toBeDefined();
  });

  it('shows none of them when signed out', async () => {
    render(<SignIn loadSession={async () => ({ signedIn: false })} search="" signedInActions={actions} />);
    await screen.findByRole('link', { name: 'Sign in with Spotify' });
    expect(screen.queryByRole('button', { name: 'End it' })).toBeNull();
  });

  it('AC-7: lets an action end the session, saying why and offering to sign in again', async () => {
    // An old error in the address bar must not reappear once the listener is signed out.
    render(<SignIn loadSession={async () => ({ signedIn: true, name: 'Ada' })} search="?signin=failed" signedInActions={actions} />);
    fireEvent.click(await screen.findByRole('button', { name: 'End it' }));

    expect(screen.getByRole('status').textContent).toBe('Your data has been deleted.');
    expect(screen.getByRole('link', { name: 'Sign in with Spotify' })).toBeDefined();
    expect(screen.queryByText('Signed in as Ada')).toBeNull();
    expect(screen.queryByRole('button', { name: 'End it' })).toBeNull();
    expect(screen.queryByRole('alert')).toBeNull();
  });
});
