// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { useState } from 'react';
import { afterEach, beforeAll, describe, expect, it, vi } from 'vitest';
import { DeleteMyData } from '../src/features/delete-my-data/DeleteMyData';
import { deleteMyData, type DeletionOutcome } from '../src/features/delete-my-data/deleteMyData.api';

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

afterEach(cleanup);

const status = (code: number) => vi.fn(async () => new Response(null, { status: code }));

describe('deleteMyData', () => {
  it('sends a DELETE with the session cookie', async () => {
    const fetcher = status(204);
    expect(await deleteMyData(fetcher)).toBe('deleted');
    expect(fetcher).toHaveBeenCalledWith('/api/my-data', { method: 'DELETE', credentials: 'same-origin' });
  });

  it.each([
    [401, 'signed-out'],
    [500, 'failed'],
    [200, 'unknown'],
    [502, 'unknown'],
    [504, 'unknown'],
  ])('reads a %i answer as %s', async (code, outcome) => {
    expect(await deleteMyData(status(code))).toBe(outcome);
  });

  it('knows that nothing was deleted when the storage could not be reached', async () => {
    const answer = (body: string) => vi.fn(async () => new Response(body, { status: 503 }));
    expect(await deleteMyData(answer('{"code":"storage_unavailable"}'))).toBe('failed');
    expect(await deleteMyData(answer('<h1>Unavailable</h1>'))).toBe('unknown');
  });

  it('cannot tell what happened when no answer arrives', async () => {
    expect(await deleteMyData(vi.fn(async () => Promise.reject(new TypeError('offline'))))).toBe('unknown');
  });
});

/** The page as far as the dialog needs it: something that opens it. */
function Page(props: { remove: () => Promise<DeletionOutcome>; onDeleted: () => void; onSignedOut: (why: string) => void }) {
  const [open, setOpen] = useState(false);
  return (
    <>
      <button type="button" onClick={() => setOpen(true)}>
        Delete my data
      </button>
      <DeleteMyData open={open} onClose={() => setOpen(false)} {...props} />
    </>
  );
}

function setUp(outcome: DeletionOutcome | Promise<DeletionOutcome> = 'deleted') {
  const remove = vi.fn(async () => outcome);
  const onDeleted = vi.fn();
  const onSignedOut = vi.fn();
  render(<Page remove={remove} onDeleted={onDeleted} onSignedOut={onSignedOut} />);
  return { remove, onDeleted, onSignedOut };
}

const click = (name: string) => fireEvent.click(screen.getByRole('button', { name }));

describe('DeleteMyData', () => {
  it('AC-1: asks and deletes nothing on its own', () => {
    const { remove } = setUp();
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(remove).not.toHaveBeenCalled();
  });

  it('AC-2: confirms first, saying what goes and that saved playlists stay in Spotify', () => {
    const { remove } = setUp();
    click('Delete my data');

    const dialog = screen.getByRole('dialog', { name: 'Delete your data?' });
    expect(dialog.textContent).toMatch(/tokens, profile, cached Liked Songs, analysis results and playlist records/);
    expect(dialog.textContent).toContain('Playlists already saved in your Spotify account stay there.');
    // Cancel comes first, so that the dialog focuses it.
    expect([...dialog.querySelectorAll('button')].map((button) => button.textContent)).toEqual(['Cancel', 'Delete permanently']);
    expect(remove).not.toHaveBeenCalled();
  });

  it('AC-3: cancelling deletes nothing and keeps the listener signed in', () => {
    const { remove, onSignedOut } = setUp();
    click('Delete my data');
    click('Cancel');

    expect(screen.queryByRole('dialog')).toBeNull();
    expect(remove).not.toHaveBeenCalled();
    expect(onSignedOut).not.toHaveBeenCalled();
  });

  it('AC-3: opens again after cancelling', () => {
    setUp();
    click('Delete my data');
    click('Cancel');
    click('Delete my data');
    expect(screen.getByRole('dialog')).toBeDefined();
  });

  it('AC-7: signs the listener out once their data is deleted', async () => {
    const { remove, onDeleted } = setUp('deleted');
    click('Delete my data');
    click('Delete permanently');

    await waitFor(() => expect(onDeleted).toHaveBeenCalledTimes(1));
    expect(remove).toHaveBeenCalledTimes(1);
  });

  it('AC-5: says that nothing was deleted when the deletion fails', async () => {
    const { onSignedOut } = setUp('failed');
    click('Delete my data');
    click('Delete permanently');

    expect((await screen.findByRole('alert')).textContent).toBe('Nothing was deleted. Please try again.');
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(onSignedOut).not.toHaveBeenCalled();
  });

  it('forgets an earlier failure when the listener tries again', async () => {
    setUp('failed');
    click('Delete my data');
    click('Delete permanently');
    await screen.findByRole('alert');
    click('Delete my data');
    expect(screen.queryByRole('alert')).toBeNull();
  });

  it('does not claim either way when no answer arrives', async () => {
    const { onSignedOut } = setUp('unknown');
    click('Delete my data');
    click('Delete permanently');

    const alert = await screen.findByRole('alert');
    expect(alert.textContent).toMatch(/cannot tell whether your data was deleted/);
    expect(alert.textContent).toMatch(/Reload the page/);
    expect(onSignedOut).not.toHaveBeenCalled();
  });

  it('says so when the session had already ended', async () => {
    const { onSignedOut } = setUp('signed-out');
    click('Delete my data');
    click('Delete permanently');

    await waitFor(() => expect(onSignedOut).toHaveBeenCalledWith(expect.stringMatching(/session had already ended/)));
  });

  it('deletes once and stays open while deleting', async () => {
    let finish: (outcome: DeletionOutcome) => void = () => {};
    const { remove, onDeleted } = setUp(new Promise<DeletionOutcome>((resolve) => (finish = resolve)));
    click('Delete my data');
    click('Delete permanently');
    click('Deleting…');

    expect(remove).toHaveBeenCalledTimes(1);
    expect((screen.getByRole('button', { name: 'Cancel' }) as HTMLButtonElement).disabled).toBe(true);
    // Escape raises "cancel"; preventing it keeps the dialog open.
    expect(fireEvent(screen.getByRole('dialog'), new Event('cancel', { cancelable: true }))).toBe(false);

    finish('deleted');
    await waitFor(() => expect(onDeleted).toHaveBeenCalled());
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('opens the dialog again when the browser closes it while deleting', async () => {
    let finish: (outcome: DeletionOutcome) => void = () => {};
    const { onSignedOut } = setUp(new Promise<DeletionOutcome>((resolve) => (finish = resolve)));
    click('Delete my data');
    click('Delete permanently');

    // Chrome closes on a second Escape even though "cancel" was prevented.
    act(() => (screen.getByRole('dialog') as HTMLDialogElement).close());

    expect(screen.getByRole('dialog', { name: 'Delete your data?' })).toBeDefined();
    expect(screen.getByRole('button', { name: 'Deleting…' })).toBeDefined();
    finish('failed');
    await screen.findByRole('alert');
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(onSignedOut).not.toHaveBeenCalled();
  });
});
