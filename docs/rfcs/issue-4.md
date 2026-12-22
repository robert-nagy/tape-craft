# RFC: Sync the full Liked Songs library

> Issue: [#4](https://github.com/robert-nagy/tape-craft/issues/4) | Created: 2026-12-22 | Status: Approved, amended 2026-12-23, in review

## Summary

A listener starts a sync from the signed-in page. TapeCraft saves one page at a time and shows committed progress. On the final page, one transaction adds new songs and removes unlikes. An interrupted scan can resume at the next offset. A fresh scan after completion reads every page again and leaves unchanged songs untouched.

## Motivation

A playlist built from the first page would silently miss most of a large library. The [PRD](../prd/liked-songs-sync.md) requires all six acceptance criteria, including recovery without duplicates and a five-field limit on Spotify data. Database #5, sign-in #3 and the Spotify client #8 have landed. Account deletion #9 already uses cascading foreign keys. Preview #6 remains separate.

## Stack and architecture

Sentinel found no architecture JSON. The accepted [ADR 0001](../adr/0001-stack-and-architecture.md) covers every choice here. Follow its vertical slices around a pure C# domain, .NET 10 minimal APIs, EF Core/Npgsql with PostgreSQL and React/TypeScript in one container. No new framework, package or top-level folder. See the amendment below for the one new layer.

- Add plain track data and sync rules in `src/TapeCraft.Domain`. Keep HTTP, JSON, EF and Spotify response types outside the domain.
- Add endpoints, response mapping and the page handler in `src/TapeCraft.Api/Features/LibrarySync`. Register them in `Program.cs`. Depend only on infrastructure interfaces for external calls.
- Add `ILibrarySyncStore` and its EF implementation under `Infrastructure/Persistence`, with registration in `PersistenceSetup.cs`. Use the existing Spotify client.
- Compose `web/src/features/library-sync` alongside Delete my data via the signed-in action slot in `web/src/main.tsx`. Keep the TapeCraft spelling and existing session callback.

## Detailed design

### What the listener sees

Opening the page reads local status only. Show “Sync Liked Songs” for a new or completed library. Show “Resume” and “Start over” with saved progress for a partial scan. Explain that Start over includes changes made while paused. After a detected change require Start over. Disable duplicate submissions while active. Update a live status region after each committed page, including “50 of 120”, “100 of 120” and “120 of 120”. An empty library finishes at “0 of 0”.

One click drives sequential browser requests. Stop on completion, failure or unmount. An interrupted response may have committed, so reread status before offering another action. Never start or resume from a mount effect. On 401 use the existing endSession callback and show “Sign in with Spotify again.” Keep deletion available during sync.

### Fetch and commit one page

1. Validate the session, action and expected revision. Use a nonblocking per-listener gate in the single API instance to refuse concurrent fetches. Release it on every exit. Read the checkpoint. Start uses zero, continue uses only the saved next offset. No database transaction spans a Spotify request.
2. Use #8's `ISpotifyWebApi.GetAsync<T>` with server-built `v1/me/tracks?limit=50&offset=N`. Its sibling `ReadPagesAsync` consumes the whole sequence and omits the total and empty page from callbacks. A single-page read exposes all three while retaining token refresh, rate-limit waits and jittered retries.
3. Validate the requested offset, total (0–10,000), items, page size and five fields before writing. Require exactly the remaining count up to 50. Only offset zero with total zero can finish empty. Preserve artist order. A null track, missing ID, malformed content or unsupported size stops the scan with an explanation. Never skip a song and declare success.
4. In a short transaction lock the owning user row, check it still exists and recheck the revision. On start replace any pending scan only after its first replacement page validates. Record each distinct ID and stage the five fields for additions only. Existing IDs reference their stored song. Advance the offset by the committed count and rotate the revision atomically. A changed total or repeated ID invalidates the scan. Commit only the restart-required state for that conflict. A failed write rolls back the entire page.
5. On the last page verify distinct membership equals the total. In that transaction remove this user's tracks absent from the scan, insert staged additions, clear temporary membership and the offset, and mark complete. Return final progress only after commit. No writes to unchanged tracks. After completion a new click scans from zero, including when the count has stayed the same.

An interruption at 100 of 120 resumes at 100. At 500 of 2,000 the next request starts with track 501, as required by #8. Future playlist readers must check completion and read the published rows in one consistent database snapshot. Pending data never feeds playlists.

## API changes

Both same-origin routes require authorisation, derive the listener from the cookie and return `Cache-Control: no-store`. No client-supplied listener, URL or offset. Require JSON for writes, reject foreign origins and unknown fields, and keep CORS disabled.

| Request | Successful response |
| --- | --- |
| GET /api/library/sync | 200 with phase, stored, total and revision. Idle means 0, null and a reserved initial revision. |
| POST /api/library/sync with action and expected revision | 200 with the new status after one page. Action is start or continue. Continue requires partial. |

Example response: `{"phase":"partial","stored":100,"total":120,"revision":"b25a300e-29ab-4cfd-a591-693a1c2aefe9"}`. The client echoes revision in the next request. Phases are idle, partial, restartRequired and complete.

Use 400/415 for invalid requests, 401 for a lost session or deleted owner, 403 for foreign origins and 409 for busy, stale or changed scans. On conflict reload status and show the applicable action. Propagate #8's sign-in response. On an exhausted rate limit return 429 with Retry-After rounded up to seconds and disable retry until then. Use 502 for Spotify failures and 503 for unavailable storage. Show fixed messages and never log payloads, track metadata or tokens. No changes to existing routes or Spotify scopes.

## Data changes

Add an EF migration and update `TapeCraftDbContext`.

- `tracks` retains Id and UserId. Require SpotifyTrackId, Name, DurationMs (nonnegative integer), ArtistNames (ordered text array) and AlbumName. Add a unique key on (UserId, SpotifyTrackId). No feature currently populates the scaffold. Fail migration on unexpected legacy rows rather than inventing song data.
- `library_syncs` holds one row per owner, phase, revision UUID, next offset and total. No row means idle. A completed row keeps the final count and revision.
- `library_sync_items` has unique (UserId, SpotifyTrackId) membership and nullable fields for pending additions only. Enforce all four remaining fields present together or all absent. No raw JSON, added dates, images, URLs, audio features or genre data. Store at most 10,000 published songs and 10,000 pending IDs per listener. A completely replaced library can temporarily require 10,000 new payloads alongside the prior set. Reset discards prior staging. Completion clears it.
- Both new tables reference users with ON DELETE CASCADE. Test #9 with partial and complete data. A deleted owner cannot be recreated by a late response. The same cascade covers the 12-month purge when it runs. Scheduling that purge is separate.

## Test plan

Write failing tests first. The Sentinel testing keys are unset, so use the repository scripts.

- Unit — `npm test`. Cover mapping and excluded fields, invalid pages, phase transitions, conflicts, progress announcements, retry timing and 401 handling. Run the architecture suite.
- Integration — `npm run test:integration`. Test migrations and update scaffold fixtures for required columns. With PostgreSQL and fake Spotify verify 0/50/51/120 tracks, repeat without track writes, equal-count replacements, unlikes only at completion, atomic rollback, lost responses and process restart at 100 and 500. Check requested offsets, two tabs, two owners sharing a song, #8 retries and #9 deletion during a fetch.
- E2E — `npm run test:e2e`. Control each response to observe intermediate counts, close and reopen, resume, start over, sign in again and confirm no Spotify read before a click.
- Load — seed 50 listeners with 10,000 songs each in a PostgreSQL scale fixture. Rescan one through fake Spotify and assert 200 sequential reads, 200 committed updates, exact IDs and no changes to other users. Keep live Spotify out of tests.

## Rollout and rollback

Apply the migration with `npm run migrate` before serving the new image. Verify a small account, interrupt and resume a larger fixture, then delete a test account. Document the controls and errors in the README. Roll back the image first, keeping the additive schema and cascades. Reverting the migration discards cached songs and pending progress, so reserve that for an explicit decision to rebuild from Spotify.

## Risks and alternatives

- [Spotify saved tracks](https://developer.spotify.com/documentation/web-api/reference/get-users-saved-tracks) exposes offset and total without a snapshot identifier. A like and unlike confined to a previously fetched prefix can leave the total and remaining pages unchanged. Resume assumes that prefix is stable. Offer Start over for edits during a pause. Always rereading the prefix would violate #8 AC-5.
- Staging protects the published library from failed reads and bounds temporary growth. In-place deletion during paging can lose songs after an outage. A long transaction would hold database resources while waiting on rate limits.
- A browser-driven loop stops when the tab closes. This preserves manual control and avoids a worker, polling and job recovery. A track Spotify cannot identify blocks completion until the source data changes.

## Amendment: review of PR #15

The maintainer approved these changes on 2026-12-23. Where they differ from the text above, they apply.

- **Layers.** ADR 0001 gains `TapeCraft.DomainLogic`. `LibrarySyncService` runs a page: it takes the per-listener gate, reads the page and saves it. The domain decides what a page means. `EfLibrarySyncStore` loads and saves, and rechecks the revision inside its transaction. Sign-in and deletion follow the same shape.
- **Requests.** `SyncRequest` is bound from the body and checked with DataAnnotations. Error answers are problem details with a fixed text, the fields at fault and a `code`.
- **Origin check.** Use the browser's `Sec-Fetch-Site`, which holds behind a TLS proxy. Without it, compare `Origin` with the origin of `SPOTIFY_REDIRECT_URI`.
- **Changed library.** A changed total or a repeated song is checked before the page itself, and so is a mismatch between the saved songs and the offset. Each leads to restartRequired.
- **Checks.** The migration `AddLibrarySyncChecks` adds the constraints on song details and durations, separately, so that databases with the first sync migration get them too.
- **Codes.** 409: `sync_busy`, `sync_out_of_date`, `library_changed`. 502: `spotify_failed`, `spotify_page_unusable`, `track_unsupported`, `library_too_large`. 429: `spotify_rate_limited`. 503: `storage_unavailable`, for every route under `/api`, the session check included. A deletion that fails still answers 500.

## Open questions

Approval includes two choices. Resume assumes no undetectable edits in the saved prefix. The 10,000-song limit applies to the published library, with temporary space for pending additions while reconciling.

## Approval

- [x] Design reviewed and approved. Implementation does not start until this is checked.
