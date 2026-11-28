# RFC: Let listeners delete their data and sign out

> Issue: #9 | Created: 2026-11-28 | Status: Implemented, in review

## Summary

A signed-in listener gets a "Delete my data" button. After a confirm dialog, `DELETE /api/my-data` removes their `users` row, and PostgreSQL removes everything that belongs to it (tokens, cached library, analysis and playlist records) in the same transaction. The browser's session cookie is deleted, and any other copy of the session stops working, because every authenticated request now checks that the listener still exists. Nothing is sent to Spotify, so saved playlists stay in the listener's account.

## Motivation

The app keeps personal data about listeners and offers no way to erase it (GDPR Article 17, issue #9). The maintainer's retention rule is that "Delete my data" removes tokens and cached library immediately. A later purge of inactive accounts needs the same deletion.

## Stack and architecture

Follows the recorded decision, [ADR 0001](../adr/0001-stack-and-architecture.md) (`sentinel architecture show` reports nothing, because the decision lives in the ADR): one feature folder on each side, `DeleteMyData` and `delete-my-data`; PostgreSQL reached through small use-case ports in `Infrastructure/Persistence`; shared session plumbing in `Web`; the schema changed by an EF Core migration. No departures.

## Detailed design

| Path | Responsibility |
| --- | --- |
| `src/TapeCraft.Domain/Track.cs`, `Analysis.cs`, `Playlist.cs` | Each gets `UserId`: the listener the record belongs to |
| `src/TapeCraft.Api/Infrastructure/Persistence/TapeCraftDbContext.cs` | Required foreign keys from `tracks`, `analysis` and `playlists` to `users`, `ON DELETE CASCADE` (as `tokens` already has) |
| `src/TapeCraft.Api/Infrastructure/Persistence/IDataDeletionStore.cs`, `EfDataDeletionStore.cs` | Port for the feature: delete everything about one listener, with one `DELETE FROM users` statement |
| `src/TapeCraft.Api/Infrastructure/Persistence/IListenerLookup.cs`, `EfListenerLookup.cs` | Port for the session check: does this listener still exist? |
| `src/TapeCraft.Api/Web/Session.cs` | `ListenerId()` reads the listener from the session; the cookie's `OnValidatePrincipal` rejects and deletes a session whose listener no longer exists, and ignores the session outside `/api` |
| `src/TapeCraft.Api/Features/DeleteMyData/` | `DELETE /api/my-data`: delete, then sign out |
| `web/src/features/delete-my-data/` | `deleteMyData()` and the `DeleteMyData` button and dialog |
| `web/public/styles.css`, `web/public/sw.js` | Button and dialog styles; the offline cache version goes up, because the stylesheet is precached |
| `web/src/features/sign-in/session.ts` | A server error or no answer means the session is unavailable, not signed out |
| `web/src/features/sign-in/SignIn.tsx` | A slot for signed-in actions, which can end the session on the page with a notice. `main.tsx` puts `DeleteMyData` in it, so neither feature imports the other |

**One transaction.** A single `DELETE` on `users` and its cascades run in one implicit PostgreSQL transaction: all rows go, or none do. Listing the tables in code was rejected, because a table added later would silently be left behind. Instead, an integration test fails when any table other than `users` and the EF migration history has no cascading foreign-key path to `users`. That makes #4 and #7 include their records.

**Endpoint.** Requires a session (401 without one). It deletes, then signs out and answers 204. If the deletion throws, it logs the error, answers 500 and leaves the cookie alone. It does not use the request's cancellation token: a confirmed deletion finishes even when the browser goes away. Deleting a listener who is already gone succeeds. The feature has no Spotify dependency.

**Old sessions.** The session cookie holds the listener's ID and is valid for 14 days, so removing it from one browser is not enough. `OnValidatePrincipal` looks the ID up on every request under `/api` that carries a session (one indexed query; the app expects under 1 request per second). A missing listener, or a session without a readable ID, is rejected and the cookie deleted. Signing in again creates a new user with a new ID, so old cookies never come back to life.

Outside `/api` the request is anonymous and the cookie is left alone (its sliding renewal is switched off there too, because the cookie handler plans it before it validates), so the health check and signing in do not depend on the lookup. A future route for signed-in listeners belongs under `/api`; anywhere else it would answer 401. If the database cannot be reached, an API request fails with 500 and the cookie is kept: no request is served on an unchecked session, and a database outage signs nobody out. The page then says it cannot check the sign-in, instead of offering to sign in.

**Cross-site requests.** The route accepts only `DELETE`. The cookie is SameSite=Lax, and the app allows no cross-origin requests, so a browser neither sends the cookie from another site nor lets another origin send `DELETE`. No antiforgery token is added.

**Frontend.** Signed in, the page shows "Delete my data". It opens a modal `<dialog>` that says what is deleted and that playlists already saved in the Spotify account stay there, with "Cancel" (focused first) and "Delete permanently". Cancel or Escape closes it without a request. While deleting, both buttons are disabled and the dialog stays open: a browser that closes it anyway (Chrome, on a second Escape) sees it opened again. Outcomes:

| Answer | Page |
| --- | --- |
| 204 | Signed out, "Your data has been deleted." and "Sign in with Spotify" |
| 401 | Signed out, with a note that the session had already ended |
| 500 (deletion or session check failed) | Still signed in, "Nothing was deleted. Please try again." |
| no answer, or any other status | Still signed in, a message that the result is unknown and to reload to check |

**App name.** During this run the maintainer asked for the app's name to be written "TapeCraft". The page, web manifest, offline page, README and the code comments in files near this change say so. Technical identifiers keep `tape-craft` or `tapecraft`: the Data Protection application name in particular must not change, or stored tokens become unreadable. A comment in `ISpotify.cs` is left to avoid a conflict with #8, and earlier ADR and RFC texts stay as written. The rule is recorded in `.sentinel/learnings/`.

## API changes

New route `DELETE /api/my-data`: 204 (data deleted, session cookie removed), 401 (no valid session), 500 (nothing deleted). Existing routes keep their shape; `GET /api/session` now answers `{"signedIn":false}` for a session whose listener was deleted, and 500 when a session cannot be checked.

## Data changes

Migration `AddDataOwners`: `tracks`, `analysis` and `playlists` each get `user_id uuid not null`, an index, and a foreign key to `users` with cascade delete. No code writes these tables yet, so they are empty and need no backfill. The migration has no default value, so it fails and changes nothing if one of them has rows after all.

#4 and #7 set `UserId` when they add their columns. If #4 prefers a shared track catalogue with a per-listener "liked song" table, the per-listener table is the one that references `users`.

## Test plan

- Unit (`npm test`): the endpoint against fake ports (AC-4, AC-5, AC-7): 204 and an expired cookie on success; 500 and a kept session on failure; 401 without a session; only `DELETE` is routed; a session whose listener is gone, or that names none, is refused and its cookie removed; a database failure during the check keeps the cookie; routes outside `/api` never check the session. Frontend (AC-1, AC-2, AC-3, AC-5, AC-7): the button only when signed in, the dialog text, cancel and Escape send nothing, each outcome in the table.
- Integration (`npm run test:integration`, Docker): the real app and PostgreSQL, with rows for two listeners in all five tables: AC-4, AC-6 and AC-9 (mine gone, the other's unchanged); AC-5 with a database trigger that makes one cascaded delete fail, so that every row remains and the session still works; AC-7 with a saved copy of the old cookie; AC-8 with every outgoing HTTP request recorded; the migration's columns and foreign keys; the guard that every table cascades from `users`.
- E2E (`npm run test:e2e`, Chromium against the published app): AC-1, AC-2, AC-3, AC-5 and the page after success (AC-7), with `/api/session` and the delete answer stubbed, because a real sign-in needs a Spotify account; unstubbed, the published app refuses a deletion without a session with 401.

## Rollout and rollback

Run `migrate` before starting the new version; nothing else is needed. Sessions of existing listeners stay valid. To roll back, deploy the previous version: it ignores the new columns, but it could not insert into these three tables without `user_id`, which it never does. `Down` of the migration drops the columns. Deleted data cannot be restored by the app; it remains in database backups until they expire (within 30 days), and restoring a backup brings it back.

## Risks and alternatives

- **A connection lost during commit.** If the database commits and the app never learns it, the app answers 500 and the page says nothing was deleted. The next request finds no listener and signs the browser out, so the mistake shows itself at once. Checking again after a failure was rejected as more code for a very unlikely case.
- **A query per authenticated request.** Acceptable at this scale. A server-side session store or a revocation list was rejected: both add state for the same lookup.
- **Writes in flight.** A sync or token refresh running during a deletion cannot insert rows for the deleted listener: the foreign keys refuse them. #4 and #8 should treat that as "listener gone".
- **Backups and logs.** Backups expire within 30 days (retention rule). The app logs no personal data about a deletion.
- **Access at Spotify.** The app cannot revoke its own authorization; the listener can remove it in their Spotify account settings. Telling them so is not part of this issue.

## Open questions

None.

## Approval

- [ ] Design reviewed and approved. Unattended run (`sentinel-sdlc-auto`): implemented without waiting for approval.
