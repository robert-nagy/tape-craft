import { mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { expect, test as base } from '@playwright/test';
import { stubLibrary } from './library.js';
import { freePort, startApp } from './server.js';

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

const button = (page, name) => page.getByRole('button', { name, exact: true });
const count = (page) => page.getByRole('region', { name: 'Liked Songs sync' }).getByRole('paragraph');
const list = (page) => page.getByRole('region', { name: 'List of songs' });
const songLink = (page, name) => list(page).getByRole('link', { name, exact: true });
const running = (page) => page.evaluate(() => document.getAnimations().filter((animation) => animation.effect.getTiming().iterations === Infinity).length);

test('a listener fills a tape, stops, resumes, reloads and logs out', async ({ page, server }) => {
  const errors = [];
  page.on('console', (message) => message.type() === 'error' && errors.push(message.text()));
  const library = await stubLibrary(page, { total: 120 });
  await page.goto(server.url);
  await expect(page.getByRole('heading', { name: 'Your tape is blank' })).toBeVisible();

  // AC-7: the pencil winds the tape while a page is read. AC-9: stopping lets that page be saved.
  const release = library.pause();
  await button(page, 'Sync Liked Songs').click();
  await expect(page.getByRole('heading', { name: 'Syncing your Liked Songs' })).toBeVisible();
  // Two reels, the pencil and its sides.
  expect(await running(page)).toBe(4);
  await button(page, 'Stop').click();
  await expect(button(page, 'Stopping…')).toBeVisible();
  release();
  await expect(count(page)).toHaveText('50 of 120 songs');
  await expect(songLink(page, 'Song 1')).toBeVisible();
  expect(library.syncs).toEqual(['start']);
  expect(await running(page)).toBe(0);

  await button(page, 'Resume').click();
  await expect(page.getByRole('heading', { name: 'All songs synced' })).toBeVisible();
  await expect(count(page)).toHaveText('120 songs');
  expect(library.syncs).toEqual(['start', 'continue', 'continue']);

  // AC-10: the songs come back without another request to Spotify, which only a sync makes.
  await page.reload();
  await expect(songLink(page, 'Song 1')).toHaveAttribute('href', 'https://open.spotify.com/track/id0');
  await expect(page.getByRole('img', { name: 'Spotify' })).toBeVisible();
  expect(await page.getByRole('img', { name: 'Spotify' }).evaluate((logo) => logo.naturalWidth)).toBeGreaterThan(0);
  expect(library.syncs).toHaveLength(3);

  await button(page, 'Ada').click();
  await page.getByRole('menuitem', { name: 'Log out' }).click();
  await expect(page.getByRole('status').first()).toHaveText('You are logged out.');
  await expect(page.getByRole('banner').getByRole('link', { name: 'Log in with Spotify' })).toBeVisible();
  // The content security policy blocked nothing.
  expect(errors).toEqual([]);
});

test('the cassette keeps its size and place while the pencil comes and goes', async ({ page, server }) => {
  const library = await stubLibrary(page, { total: 50, stored: 50 });
  await page.goto(server.url);
  await expect(button(page, 'Sync again')).toBeVisible();
  const cassette = () => page.locator('.tape > rect').first().boundingBox();
  const pencil = page.locator('.pencil-place');
  const before = await cassette();
  await expect(pencil).toHaveCSS('opacity', '0');

  const release = library.pause();
  await button(page, 'Sync again').click();
  await expect(pencil).toHaveCSS('opacity', '1');
  expect(await cassette()).toEqual(before);

  release();
  await expect(button(page, 'Sync again')).toBeVisible();
  await expect(pencil).toHaveCSS('opacity', '0');
  expect(await cassette()).toEqual(before);
});

test('AC-8: with reduced motion nothing turns, and the tape still shows the progress', async ({ page, server }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  const library = await stubLibrary(page, { total: 100, stored: 50 });
  await page.goto(server.url);
  const release = library.pause();
  await button(page, 'Resume').click();
  await expect(button(page, 'Stop')).toBeVisible();

  expect(await running(page)).toBe(0);
  await expect(count(page)).toHaveText('50 of 100 songs');
  const reels = page.locator('.reel .wound:first-child');
  expect(await reels.evaluateAll((all) => all.map((reel) => reel.getAttribute('r')))).toEqual(['41', '41']);
  release();
  await expect(count(page)).toHaveText('100 songs');
});

test('AC-12: a list of 10,000 songs scrolls to its end with few rows and requests', async ({ page, server }) => {
  const library = await stubLibrary(page, { total: 10_000, stored: 10_000 });
  await page.goto(server.url);
  await expect(songLink(page, 'Song 1')).toBeVisible();

  await list(page).evaluate((element) => element.scrollTo(0, element.scrollHeight));
  await expect(songLink(page, 'Song 10000')).toBeInViewport();
  expect(await list(page).getByRole('row').count()).toBeLessThan(60);
  expect(library.offsets).toEqual([0, 9_950]);
  // Every row has the height the list reckons with, or the end would be out of place.
  const heights = await list(page).locator('tbody tr:not(.gap)').evaluateAll((rows) => rows.map((row) => row.getBoundingClientRect().height));
  expect(new Set(heights)).toEqual(new Set([56]));

  // The keyboard alone scrolls it too.
  await list(page).focus();
  await page.keyboard.press('Home');
  await expect(songLink(page, 'Song 1')).toBeInViewport();
});

test('going back through the songs with the keyboard never hides the focus under the header', async ({ page, server }) => {
  await stubLibrary(page, { total: 200, stored: 200 });
  await page.goto(server.url);
  await expect(songLink(page, 'Song 1')).toBeVisible();
  await list(page).evaluate((element) => element.scrollTo(0, 40 * 56 + 20));
  await songLink(page, 'Song 44').focus();

  const header = await page.getByRole('columnheader', { name: 'Song' }).boundingBox();
  for (let presses = 0; presses < 12; presses++) {
    await page.keyboard.press('Shift+Tab');
    const focused = await page.locator('a:focus').boundingBox();
    expect(focused.y).toBeGreaterThanOrEqual(header.y + header.height);
  }
});

test('AC-3: a picture that cannot be loaded gives way to an initial', async ({ page, server }) => {
  await page.route('https://i.scdn.co/**', (route) => route.abort());
  await stubLibrary(page, { total: 10, pictureUrl: 'https://i.scdn.co/image/gone' });
  await page.goto(server.url);
  await expect(page.locator('span.avatar')).toHaveText('A');
});

test('the content security policy lets a picture from Spotify show', async ({ page, server }) => {
  await page.route('https://i.scdn.co/**', (route) =>
    route.fulfill({ contentType: 'image/svg+xml', body: '<svg xmlns="http://www.w3.org/2000/svg" width="80" height="80"/>' }),
  );
  await stubLibrary(page, { total: 10, pictureUrl: 'https://i.scdn.co/image/ada' });
  await page.goto(server.url);
  await expect.poll(() => page.locator('img.avatar').evaluate((picture) => picture.naturalWidth)).toBe(80);
});

for (const [screen, options, ready] of [
  ['logged out', null, (page) => page.getByRole('banner').getByRole('link', { name: 'Log in with Spotify' })],
  ['blank', { total: 120 }, (page) => button(page, 'Sync Liked Songs')],
  ['stopped', { total: 10_000, stored: 5_000 }, (page) => songLink(page, 'Song 1')],
  ['synced', { total: 10_000, stored: 10_000 }, (page) => songLink(page, 'Song 1')],
]) {
  test(`AC-13: on a 360-pixel phone the ${screen} screen does not scroll sideways`, async ({ page, server }) => {
    await page.setViewportSize({ width: 360, height: 740 });
    if (options) await stubLibrary(page, options);
    else await page.route('**/api/session', (route) => route.fulfill({ json: { signedIn: false } }));
    await page.goto(server.url);
    await expect(ready(page)).toBeVisible();
    if (options) await button(page, 'Ada').click();

    const wider = await page.evaluate(() =>
      [document.documentElement, ...document.querySelectorAll('.scroll')].filter((element) => element.scrollWidth > element.clientWidth).length,
    );
    expect(wider).toBe(0);
    if (options?.stored) await expect(page.getByRole('columnheader', { name: 'Album' })).toBeHidden();
  });
}
