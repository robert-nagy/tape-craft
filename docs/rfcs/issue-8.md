# RFC: Add Spotify API client with token refresh and rate-limit handling

> Issue: #8 | Created: 2026-11-28 | Status: Implemented, in review

## Summary

One client calls the Spotify Web API on a listener's behalf. It uses the stored access token, refreshes it once when Spotify answers 401, deletes the tokens when Spotify answers `invalid_grant`, waits out HTTP 429 for at least `Retry-After`, and repeats safe requests after a 5xx with jittered exponential backoff. A resumable paged read lets a bulk job continue after the items it has already stored. Sign-in's two Spotify requests go through the same waiting and retrying.

## Motivation

Library sync (#4) and playlist saving (#7) both call Spotify as the listener. Without shared handling, an expired token fails the call, a 429 is not waited out, a 5xx stops a bulk job, and a stopped sync starts again from the first track.

## Stack and architecture

No `.sentinel/architecture.json`; the decision is [ADR 0001](../adr/0001-stack-and-architecture.md): C# on .NET 10, vertical slices around a pure domain. Follows it, with no new package, project, layer or folder:

- Spotify adapters in `Infrastructure/Spotify`, the token port in `Infrastructure/Persistence`, the HTTP concern in `Web`. The domain is unchanged.
- Features may depend only on interfaces from `Infrastructure`, so a bulk job reads pages through `ISpotifyWebApi` with plain .NET types.

## Detailed design

| Path | Responsibility |
| --- | --- |
| `Infrastructure/Spotify/SpotifySender.cs` | Sends one request with 429 waits and 5xx backoff; remembers each host's rate limit (singleton) |
| `Infrastructure/Spotify/ISpotifyWebApi.cs`, `SpotifyWebApi.cs` | `GetAsync<T>(userId, path)`: the Web API as the listener, with one refresh and retry on 401; `ReadPagesAsync<T>`: a paged collection from a given offset |
| `Infrastructure/Spotify/SpotifyExceptions.cs` | `SpotifyException` (moved from `SpotifyClient.cs`), `SpotifySignInRequiredException`, `SpotifyRateLimitedException` |
| `Infrastructure/Spotify/SpotifyTokenRefresher.cs` | One refresh at a time per listener; saves the new tokens or deletes them |
| `Infrastructure/Spotify/SpotifyClient.cs` | Gains `RefreshAsync`; all its requests go through `SpotifySender` |
| `Infrastructure/Spotify/SpotifyAnswer.cs` | Reads answers and error codes; refusals are reported by status only |
| `Infrastructure/Persistence/ISpotifyTokenStore.cs`, `EfSpotifyTokenStore.cs` | Find, replace and delete a listener's tokens |
| `Infrastructure/Persistence/EfSignInStore.cs` | Saves again when a row it read was deleted meanwhile |
| `Web/SpotifySignInRequired.cs` | Turns `SpotifySignInRequiredException` into a 401 and ends the session |

### Calling the Web API

`GetAsync` accepts a path relative to `https://api.spotify.com/`, or an absolute URL on that host (Spotify's `next` links). Anything else is refused before a token is read, so a token never leaves for another host.

1. No stored tokens: `SpotifySignInRequiredException`.
2. Send with the stored access token.
3. On 401, refresh (below) and send once more. A second 401 is reported as a `SpotifyException`; the tokens stay.
4. Any other non-success status, an unreadable body or a network failure is a `SpotifyException`. Messages name the step and status only.

Only `GET` exists, which is all #4 needs. #7 adds writing, and decides which writes are safe to repeat.

### Refreshing (AC-1, AC-2)

`POST https://accounts.spotify.com/api/token` with `grant_type=refresh_token`, `refresh_token` and `client_id` (PKCE, no secret). Spotify may return a new refresh token and revoke the old one; without one, the old one is kept.

Because the old refresh token can stop working, two refreshes must not race:

- A per-listener lock (in process; ADR 0001 deploys one container) lets one call refresh. The others then find a different stored access token and use it.
- A caller can give up while the refresh waits between attempts. It cannot cancel an attempt in progress or the saving of the result, so a rotated token is not lost between Spotify's answer and the database.
- The store replaces or deletes the row only if it still holds the refresh token that was used, checked under a row lock (`SELECT … FOR UPDATE`). A sign-in in between wins; tokens deleted in between (such as by #9) are never written again.
- The store uses its own `DbContext`, so saving tokens never saves a caller's unfinished changes.
- A sign-in that read the token or user row just before it was deleted saves again, so the sign-in does not fail.

On `invalid_grant` the tokens are deleted and `SpotifySignInRequiredException` is thrown. Any other refusal keeps them.

### Asking the listener to sign in again (AC-2)

`Web/SpotifySignInRequired.cs` catches the exception during a request, deletes the session cookie and answers `401 {"error":"spotify_sign_in_required","message":"Sign in with Spotify again."}`. The page then shows its signed-out state with "Sign in with Spotify". No screen calls Spotify yet, so the first one (#4) has to act on this answer.

### Rate limits and server errors (AC-3, AC-4)

| Case | Behaviour |
| --- | --- |
| 429 with `Retry-After` (seconds or date) | Wait at least that long, measured with a monotonic clock, then repeat. The limit is remembered per host, so other calls wait too |
| 429 without `Retry-After` | Wait 1, 2, 4, 8, 16 seconds |
| `Retry-After` over 60 seconds, or a sixth 429 for one call | `SpotifyRateLimitedException` carrying the time to wait; no earlier request is sent |
| 5xx on a repeatable request | Up to 3 attempts in all. Before attempt *n*+1 wait a random time between 0 and min(30 s, 1 s × 2^(*n*−1)); then `SpotifyException` |
| 5xx on the code exchange | Reported at once: an authorization code works only once |
| Network failure or 10-second timeout | `SpotifyException` at once (not in the issue's scope) |

Web API reads and token refreshes are repeatable.

### Resuming a bulk job (AC-5)

`ISpotifyWebApi.ReadPagesAsync(userId, path, startOffset, pageSize, storePage)` asks for the page at `startOffset`, passes its items and the next offset to `storePage`, and goes on until the offset reaches the total. A job saves the items and the next offset together, and passes the saved offset on the next start. A page without items or a total, or an empty page before the end, is an error, so a partial read is never reported as complete.

No table is added here: #4 owns the library and its checkpoint. #4 also has to handle likes and unlikes between runs, which move offsets in Liked Songs.

### Tracks and artists

No lookup of tracks or artists is added, so no multi-item request exists. `GetAsync` asks for whatever single resource its caller names.

## API changes

No new route. Any route that calls Spotify can now answer `401 {"error":"spotify_sign_in_required", …}` and delete the session cookie.

Inside the code: new `ISpotifyWebApi` and `ISpotifyTokenStore`; `SpotifyClient` takes a `SpotifySender`.

Sign-in changes: its token and profile requests now wait out short rate limits, and the profile request is repeated after a 5xx. Because failures are now wrapped in `SpotifyException`, the sign-in warning also logs the underlying cause (such as a TLS or JSON error), never a code or token.

## Data changes

None. No migration: the client updates and deletes rows of the existing `tokens` table.

## Test plan

- Unit (`npm test`), with Spotify faked at the HTTP boundary, a fake clock and an in-memory token store: AC-1 refresh and one retry, the refresh request, a second 401, concurrent calls refreshing once; AC-2 `invalid_grant` deletes the tokens, other errors keep them, and through the real app the 401 ends the session; AC-3 no request before `Retry-After` has passed, shared between calls, date form, missing header, too long and too many; AC-4 three attempts, the backoff bounds and cap, recovery, no repeat of the code exchange; AC-5 a stand-in bulk job over 2000 tracks that stops after 500 and resumes at offset 500; refusal of other hosts; no token in any message.
- Integration (`npm run test:integration`, PostgreSQL in Docker): a sign-in succeeds when its token or user row is deleted while it saves; a refresh stores the new tokens encrypted; `invalid_grant` removes the row and leaves other listeners alone; the store leaves tokens alone that changed meanwhile, and writes nothing for deleted ones; the lock holds against a concurrent update; AC-5 with the stand-in job's items and offset in the database across two app instances.
- E2E (`npm run test:e2e`): no new test. No page or route calls Spotify as the listener yet; the existing tests cover sign-in's redirect and errors.

## Rollout and rollback

No configuration, migration or flag. Roll back by reverting the pull request.

## Risks and alternatives

- **Several app instances** would each have their own refresh lock and rate-limit memory. ADR 0001 runs one container; the row check still stops a stale result overwriting newer tokens, but a second instance could get `invalid_grant` for a token the first just rotated, find the row not yet updated, and delete it.
- **A lost refresh answer** (timeout after Spotify rotated the token) means the listener has to sign in again. Nothing on this side can recover it.
- **Refresh before expiry** was left out: the issue asks for a refresh when Spotify rejects the token, which costs one request per hour and listener.
- **Long waits inside a request.** A call can wait several minutes in the worst case (five 60-second limits). How #4 runs a sync decides whether that is acceptable there.
- **`Microsoft.Extensions.Http.Resilience` (Polly)** was rejected: a new dependency to express the few rules above, with the token refresh still written by hand.
- **A `DelegatingHandler`** for retries was rejected: `HttpClient.Timeout` would cover all attempts and waits together.
- **Ending the session in `/api/session` when tokens are missing** was left out: it changes session code that #9 is changing at the same time.

## Open questions

None that blocks implementation. One for #4: the Spotify exceptions are classes in `Infrastructure`, which features may not use (ADR 0001, rule 3). A feature that has to tell "sign in again" or "rate limited" apart from other failures needs a decision on how it learns that.

Choices made without the maintainer, to confirm in the pull request:

- "Up to 3 attempts" (AC-4) counts the first request.
- The limits of 60 seconds and five waits for a 429.
- The sign-in prompt is the 401 answer and the signed-out page; no new message on screen yet.
- AC-5 is proven with a stand-in job, as the issue allows.

## Approval

- [ ] Design reviewed and approved. Unattended run (`sentinel-sdlc-auto`): implemented without waiting for approval.
