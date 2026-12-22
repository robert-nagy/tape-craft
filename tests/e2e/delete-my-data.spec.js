import { mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { expect, test as base } from '@playwright/test';
import { freePort, startApp } from './server.js';

// A signed-in listener needs a Spotify account and a database, so the browser tests answer the session and
// the deletion themselves. The whole deletion runs against PostgreSQL in the integration tests.
const databaseUrl = 'postgres://127.0.0.1:1/tapecraft';

const test = base.extend({
  server: async ({}, use) => {
    const keysDir = await mkdtemp(path.join(tmpdir(), 'tape-craft-keys-'));
    const app = await startApp({ databaseUrl, port: await freePort(), keysDir });
    await use(app);
    await app.stop();
    await rm(keysDir, { recursive: true, force: true });
  },
});

// A service worker would answer some requests before the stubs see them.
test.use({ serviceWorkers: 'block' });

/** Opens the page as Ada; the deletion is answered with `status`. Returns the methods the page sent for it. */
async function openSignedIn(page, server, status = 204) {
  const deletions = [];
  await page.route('**/api/session', (route) => route.fulfill({ json: { signedIn: true, name: 'Ada' } }));
  await page.route('**/api/library/sync', (route) => route.fulfill({ json: {
    phase: 'idle', stored: 0, total: null, revision: '00000000-0000-0000-0000-000000000000',
  } }));
  await page.route('**/api/my-data', (route) => {
    deletions.push(route.request().method());
    return route.fulfill({ status });
  });
  await page.goto(server.url);
  await expect(page.getByText('Signed in as Ada')).toBeVisible();
  return deletions;
}

const ask = (page) => page.getByRole('button', { name: 'Delete my data' });

test('a listener starts a sync and sees the committed count', async ({ page, server }) => {
  await openSignedIn(page, server);
  await page.route('**/api/library/sync', async (route) => {
    if (route.request().method() === 'GET') return route.fulfill({ json: {
      phase: 'idle', stored: 0, total: null, revision: '00000000-0000-0000-0000-000000000000',
    } });
    return route.fulfill({ json: {
      phase: 'complete', stored: 2, total: 2, revision: '11111111-1111-1111-1111-111111111111',
    } });
  });
  await page.getByRole('button', { name: 'Sync Liked Songs' }).click();
  await expect(page.getByRole('status').last()).toHaveText('2 of 2');
});

test('AC-1, AC-2: a signed-in listener finds the action and is told that saved playlists stay', async ({ page, server }) => {
  const deletions = await openSignedIn(page, server);
  await ask(page).click();

  const dialog = page.getByRole('dialog', { name: 'Delete your data?' });
  await expect(dialog).toBeVisible();
  await expect(dialog).toContainText('Playlists already saved in your Spotify account stay there.');
  await expect(dialog.getByRole('button', { name: 'Cancel' })).toBeFocused();
  expect(deletions).toEqual([]);
});

for (const [how, cancel] of [
  ['the Cancel button', (page) => page.getByRole('button', { name: 'Cancel' }).click()],
  ['Escape', (page) => page.keyboard.press('Escape')],
]) {
  test(`AC-3: cancelling with ${how} deletes nothing`, async ({ page, server }) => {
    const deletions = await openSignedIn(page, server);
    await ask(page).click();
    await cancel(page);

    await expect(page.getByRole('dialog')).toBeHidden();
    await expect(ask(page)).toBeFocused();
    await expect(page.getByText('Signed in as Ada')).toBeVisible();
    expect(deletions).toEqual([]);
  });
}

test('a second Escape does not close the dialog while the deletion is running', async ({ page, server }) => {
  await openSignedIn(page, server);
  let answer;
  const held = new Promise((resolve) => (answer = resolve));
  // Routes added later come first: this one holds the answer back.
  await page.route('**/api/my-data', async (route) => {
    await held;
    await route.fulfill({ status: 204 });
  });
  await ask(page).click();
  await page.getByRole('button', { name: 'Delete permanently' }).click();
  await page.keyboard.press('Escape');
  await page.keyboard.press('Escape');
  await page.keyboard.press('Escape');

  // Let the browser deliver any "close" event before looking.
  await page.evaluate(() => new Promise((resolve) => setTimeout(resolve, 100)));
  await expect(page.getByRole('dialog')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Deleting…' })).toBeDisabled();

  answer();
  await expect(page.getByRole('status').first()).toHaveText('Your data has been deleted.');
  await expect(page.getByRole('dialog')).toBeHidden();
});

test('AC-5: a failed deletion leaves the listener signed in and says nothing was deleted', async ({ page, server }) => {
  const deletions = await openSignedIn(page, server, 500);
  await ask(page).click();
  await page.getByRole('button', { name: 'Delete permanently' }).click();

  await expect(page.getByRole('alert')).toHaveText('Nothing was deleted. Please try again.');
  await expect(page.getByText('Signed in as Ada')).toBeVisible();
  await expect(page.getByRole('dialog')).toBeHidden();
  expect(deletions).toEqual(['DELETE']);
});

test('AC-7: after the deletion the page is signed out and offers to sign in again', async ({ page, server }) => {
  const deletions = await openSignedIn(page, server);
  await ask(page).click();
  await page.getByRole('button', { name: 'Delete permanently' }).click();

  await expect(page.getByRole('status').first()).toHaveText('Your data has been deleted.');
  await expect(page.getByRole('link', { name: 'Sign in with Spotify' })).toBeVisible();
  await expect(ask(page)).toBeHidden();
  expect(deletions).toEqual(['DELETE']);
});

test('the published app deletes nothing without a session, and offers no deletion', async ({ page, request, server }) => {
  expect((await request.delete(`${server.url}/api/my-data`)).status()).toBe(401);
  expect((await request.get(`${server.url}/api/my-data`)).status()).toBe(405);

  await page.goto(server.url);
  await expect(page.getByRole('link', { name: 'Sign in with Spotify' })).toBeVisible();
  await expect(ask(page)).toBeHidden();
});
