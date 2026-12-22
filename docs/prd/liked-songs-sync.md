# PRD: Sync the full Liked Songs library

> Slug: liked-songs-sync | Created: 2026-12-22 | Issue: [#4](https://github.com/robert-nagy/tape-craft/issues/4)

## 1. Context & Problem Statement

Every time a listener wants to build a playlist, songs missing from TapeCraft are silently excluded. Checking up to 10,000 likes by hand is impractical. A signed-in listener needs to start a sync, see how much has been saved and repeat it after liking or unliking songs. A playlist may use only a completed library. Success means exact membership for a stable Spotify library, with one record per listener and track.

The [gap analysis cited in #4](https://github.com/robert-nagy/tape-craft/issues/4#issue-body) motivated this work. [Database #5](https://github.com/robert-nagy/tape-craft/issues/5), [sign-in #3](https://github.com/robert-nagy/tape-craft/issues/3), [Spotify client #8](https://github.com/robert-nagy/tape-craft/issues/8) and [deletion #9](https://github.com/robert-nagy/tape-craft/issues/9) are implemented. Follow [ADR 0001](../adr/0001-stack-and-architecture.md).

Non-goals include background or scheduled sync, export, analysis, genres, audio features, playlist creation or preview, Spotify writes and a new deletion or inactivity scheduler. Existing account deletion must cover all sync data.

## 2. Functional Requirements

### FR-1: Start and finish a manual sync (AC-1)

- Given a signed-in listener with 120 Liked Songs
- When they choose “Sync Liked Songs”
- Then TapeCraft stores all 120 and shows “120 of 120” only after the final commit.

- Given a previously populated library with zero likes now on Spotify
- When the listener syncs and Spotify confirms an empty first page with total zero
- Then the library is empty and progress reads “0 of 0”.

### FR-2: Show durable progress (AC-2)

- Given 10,000 Liked Songs
- When the sync processes each page of 50
- Then an accessible status reports “50 of 10000”, “100 of 10000” and every committed count through “10000 of 10000”, excluding older songs still awaiting reconciliation.

### FR-3: Repeat safely (AC-3)

- Given 120 songs already synced and no changes
- When the listener starts another sync
- Then exactly 120 distinct songs remain, with zero rewrites of unchanged song records.

### FR-4: Resume after interruption (AC-4)

- Given an interrupted sync with 100 of 120 songs committed and unchanged Spotify membership
- When the listener chooses Resume after reopening TapeCraft
- Then the first Spotify request starts at offset 100, all 120 are stored once and the checkpoint is cleared.

- Given a failed page or a browser closed mid-sync
- When the listener returns
- Then the last committed progress is visible, no partial set is offered for playlist use and no request to Spotify starts without a listener action.

### FR-5: Reconcile membership (AC-5)

- Given a synced song was unliked and another liked before a fresh sync
- When that sync completes
- Then only the newly liked song is added and the unliked song is removed, even though the total stayed constant.

- Given a changed total or repeated track ID during a scan
- When TapeCraft detects the inconsistency
- Then it withholds completion and removal of unseen songs and offers a fresh scan from zero.

### FR-6: Limit stored song data (AC-6)

- Given a synced song
- When its stored record is inspected
- Then its only Spotify content is track ID, name, duration in milliseconds, ordered artist names and album name. Exclude audio features, genres, images, preview URLs, timestamps and raw responses.

## 3. Non-Functional Requirements

- NFR-1: Support 50 users with up to 10,000 songs per completed library, with 100% of reads and writes scoped to the signed-in user.
- NFR-2: Request at most 50 songs per page. A stable 10,000-song scan uses 200 requests to Spotify excluding retries and token refresh, with 100% of pages fetched sequentially per listener.
- NFR-3: Commit the page and checkpoint in 1 transaction, with 0 lost committed pages after restart. Honour 100% of Retry-After intervals and cap repeatable 5xx failures at 3 attempts through #8.
- NFR-4: Account deletion removes 100% of related rows in the same transaction. The 12-month inactivity policy uses the same cascade when an account is purged.

## 4. Security

Authentication uses the existing Spotify OAuth PKCE session and secure HttpOnly cookie. Authorisation (RBAC) gives the Listener role access only to its own status and sync. Derive ownership from the validated session on every request. Keep user-library-read tokens encrypted server-side. No administrative route.

Input validation rejects unknown actions, forged offsets, extra fields and invalid revisions. Require same-origin JSON mutations with no cross-origin access. Validate Spotify page bounds, totals, distinct nonblank IDs, names, ordered artists, album and nonnegative integer durations before committing. Reject malformed or unavailable entries as a page failure. Return fixed error messages. Exclude tokens, song data and upstream bodies from logs, browser storage and caches.

## 5. Data Models

- User owns Tracks through UserId. Track has an internal Id, UserId and the five FR-6 fields. Enforce unique (UserId, SpotifyTrackId).
- LibrarySync has one row per user with revision, phase, next offset and total. Sync membership records which IDs this listener has committed during the scan. Drop temporary membership on completion or reset. Cascade all rows on user deletion.
- Only a complete phase permits playlist reads. The count during a scan is distinct committed membership. Spotify [saved tracks](https://developer.spotify.com/documentation/web-api/reference/get-users-saved-tracks) uses offsets. Equal-count substitutions inside an already read prefix can escape detection. A fresh sync revisits every page.

## 6. API Contracts

- `GET /api/library/sync` returns 200 with phase (idle, partial, restartRequired or complete), stored, total (null before first result) and opaque revision. No Spotify call.
- `POST /api/library/sync` takes JSON with action (start or continue) and revision. Start reads page zero, continue reads the saved offset. Return 200 with updated status after one committed page. The browser continues sequentially until complete or interrupted.
- Both return 401 for sign-in required and 503 for temporary storage failure. POST returns 400 for invalid input, 415 for unsupported media type, 409 for conflicting progress or detected drift, 429 with Retry-After for rate limits and 502 for unusable Spotify responses. Reload status after conflicts or uncertain writes. Require another explicit action after an interruption.

## 7. Test Strategy Matrix

| Tier | Scope | Tooling |
| --- | --- | --- |
| Unit | FR-1–6 mapping, page validation, empty and final pages, progress and retry controls, sign-in expiry | xUnit, Vitest and Testing Library |
| Integration | FR-1–6, NFR-1–4 with real migrations, interrupted transaction, restart at 100 and 500, duplicate submissions, two users, deletion during fetch, 429 and 5xx | Testcontainers PostgreSQL and fake Spotify |
| E2E | Manual start, 50/100/120 progress, reload and resume, completed repeat, expired session and an empty library | Playwright with controlled Spotify responses |
| Load | 50 users seeded with 10,000 songs each, one full repeat against fake Spotify, assert 200 page reads, exact membership and unchanged row identities | xUnit scale fixture with PostgreSQL and request counters |
