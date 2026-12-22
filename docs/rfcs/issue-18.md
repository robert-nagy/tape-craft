# RFC: Show synced songs on a rolling tape, with a profile menu

> Issue: #18 | Created: 2026-12-23 | Status: Approved

## Summary

TapeCraft gets a top bar with a profile menu, and a page body that shows the listener's tape: blank at first, then filling with songs while a pencil winds it. Listeners can stop a sync, browse the songs TapeCraft saved, and log out. The server gains three things: a way to read saved songs in pages, the order of those songs, and a log-out route.

## Motivation

A first sync shows only a counter. Listeners cannot see which songs arrived, stop without closing the page, browse the result, or log out. The maintainer asked for this after testing #4 and approved the layout from an interactive mockup.

## Stack and architecture

Follows ADR 0001. No new language, framework, package, project or top-level folder. There is one new feature, `LibrarySongs`, with the same shape as the others: an endpoint, a service and a small store.

## Detailed design

### Screens

| State | Top bar, right | Body |
| --- | --- | --- |
| Logged out | "Log in with Spotify" | Large cassette, one line on what TapeCraft does, "Log in with Spotify" |
| No songs yet | Picture, name, menu | "Your tape is blank", "Sync Liked Songs" |
| Syncing | same | Pencil winding the cassette, "N of total songs", "Stop", the song list |
| Stopped | same | The same without movement, "Resume" and "Start over" |
| Synced | same | Full tape, "N songs", "Sync again", the song list |

The existing messages for limits, errors, a changed library and an ended session stay, and appear between the tape and the list. The wording changes from "Sign in" to "Log in" everywhere.

The menu holds "Log out" and "Delete my data". Deleting opens a dialog that asks for confirmation.

### The tape

One SVG drawn in the page, with no images or animation library. The tape on each reel follows `stored / total`. While a sync runs, CSS turns the reels. The pencil sits inside the toothed hole of the right-hand hub, as when winding a real cassette by hand, and turns around its own length at the hub's speed. With reduced motion switched on, nothing turns and the reels still show progress.

### The song list

- The list knows how many songs there are, and asks for a page of 50 only when it scrolls into view. The sync response stays as it is: after each saved page, the list fetches that page's songs like any other. That gives one way to get songs, at the cost of one small request per page. (The first sketch sent the songs along with the sync response.)
- Only the visible rows and a few around them are in the page, so 10,000 songs stay fast. Rows have a fixed height, and long names are shortened.
- Starting over empties the list. So does finding out that another tab moved the sync on.
- Each song name links to that song on Spotify, and Spotify's logo appears under the list. [Spotify's design guidelines](https://developer.spotify.com/documentation/design) require both wherever its song details are shown. This was not in the approved mockup. The logo file comes from Spotify's own download page and is served by TapeCraft.

### Stopping

"Stop" shows "Stopping…" until the page being read is saved, then no further page is requested. Closing the browser tab keeps working as it does today.

### Which songs are shown

During an unfinished sync the list shows the songs read so far; otherwise it shows the library. A second sync therefore refills the list from the top, while the earlier library stays saved until the new one is complete.

### Profile picture

The picture's link goes into the encrypted session cookie, next to the name that is already there, and not into the database. Nothing new has to be stored or deleted, and it refreshes at every login. Only `https://i.scdn.co` links are kept, the one image server Spotify documents; the content security policy allows images from it and nowhere else new. In every other case the listener sees their initial. This includes listeners who are already logged in, until their next login.

### Files

| Where | Change |
| --- | --- |
| `TapeCraft.Domain` | `Position` on `Track` and `LibrarySyncItem`; `PictureUrl` on `SpotifyProfile` |
| `TapeCraft.DomainLogic/LibrarySongs/` | New: `LibrarySongsService`, which chooses between synced-so-far and library, and `ILibrarySongsStore` |
| `TapeCraft.DomainLogic/LibrarySync`, `SignIn` | Pass on positions; return the picture link with the listener |
| `TapeCraft.Api/Features/LibrarySongs/` | New: endpoint, request and response |
| `TapeCraft.Api/Features/SignIn/` | Log-out route, picture in the session |
| `TapeCraft.Api/Infrastructure/` | `EfLibrarySongsStore`, positions in `EfLibrarySyncStore`, `images` in the profile answer |
| `web/src/App.tsx`, `LibraryScreen.tsx` | New: decide which screen to show; `main.tsx` only starts the app |
| `web/src/features/top-bar/`, `tape/`, `library-songs/` | New: top bar and menu, cassette, song list with `librarySongs.api.ts` |
| `web/src/features/library-sync/`, `sign-in/`, `delete-my-data/` | Adapted to the new layout; `landing/` is removed |
| `web/public/` | `sw.js`: cache version raised, because `styles.css` changes; Spotify's logo; `offline.html` |
| `TapeCraft.Api/Web/` | `WholeNumberAttribute`, so that text in `offset` or `limit` is reported by field; pictures from `i.scdn.co` in the content security policy |

## API changes

| Route | Change |
| --- | --- |
| `GET /api/library/songs?offset=0&limit=50` | New. Returns `{ total, songs: [{ spotifyTrackId, name, artistNames, albumName, durationMs }] }` for the logged-in listener, in Spotify's order. `total` is the number of songs that can be listed now. `offset` is at least 0 and `limit` is 1 to 50; anything else answers 400 with the fields at fault. 401 without a session |
| `DELETE /api/session` | New. Clears this browser's session cookie and answers 204. Accepts requests from TapeCraft's own page only. Saved songs are kept |
| `GET /api/session` | Adds `pictureUrl`, which can be null |

## Data changes

One migration:

- `tracks.position`: a number that may be empty, because the order of libraries synced earlier is unknown. Those songs are listed in a fixed order, roughly the one they were stored in, until the next sync.
- `library_sync_items.position`: a required number.
- Both must be 0 or higher, and both tables get an index on listener and position.
- Unfinished syncs are dropped, because their saved pages have no order. Listeners who already have a library are back to it, marked as synced; the others start their sync again. Finished libraries are kept.

A completed sync now also updates the position of songs the library already had. Their other details stay untouched, as today.

The migration builds on `AddLibrarySyncChecks` from #19.

## Changes since approval

Found when the design was checked against the code. The maintainer accepted these on 2026-12-23:

- The migration keeps listeners with a library out of the "blank tape" state, as described under "Data changes".
- During a second sync the list takes the details of songs the library already has from `tracks`, because the sync stores only their IDs. The sync's phase and the songs are read from one database snapshot, so the last page of a sync cannot make the list look empty.
- States the screen table leaves out: while the session or progress loads, or cannot be read, the tape shows with the existing message. A library that changed offers only "Start over". An empty library shows the blank tape and says that no Liked Songs were found. A failed log-out or song page says so.
- Reduced motion is tested end to end, because the frontend tests do not apply CSS.
- `offline.html` keeps its centred layout through a class of its own, because it shares `styles.css`.
- The confirmations after deleting the data and after logging out show in a toast at the bottom centre. It closes after 5 seconds, or earlier with its close button, and waits while it is hovered or focused. An ended session and errors stay on the page. Asked for by the maintainer while testing.
- The cassette keeps its size when a sync starts or ends: the room for the pencil is always kept, and the pencil slides in and out.

## Test plan

- Unit: positions across pages; which songs the service returns in each sync phase; the picture is dropped for other hosts and missing images; offset and limit limits; log-out's same-origin check; the content security policy; architecture rules.
- Frontend: every screen in the table; menu by mouse and keyboard; initial in place of a missing or broken picture; Stop waits for the current page; pages load on scroll; the list empties on start over; progress is announced at the start, every 10 percent and the end; reduced motion.
- Integration: the migration, including dropping unfinished syncs and keeping finished libraries; order after a first and second sync; stopping a second sync keeps the library; one listener never receives another's songs; deletion removes everything.
- E2E: log in, sync, stop, resume, reload, log out, and delete my data; 360-pixel width without sideways scrolling; a list of 10,000 songs scrolled to the end.

## Rollout and rollback

Ships in one PR. Run the migration, then deploy, as usual. The old version cannot save sync pages once `position` is required, so a rollback also needs the migration reverted. That loses only the order, which the next sync restores.

## Risks and alternatives

- **Logging out ends the session in this browser only.** Sessions live in the cookie, so a copy of the cookie would keep working until it expires, after at most 14 days without use. Ending it everywhere needs sessions stored on the server, which is a separate decision. The issue's AC-4 says this.
- **Another tab starts over while this one scrolls.** The list can briefly mix old and new songs until this tab next talks to the sync. Reloading fixes it.
- **Profile pictures from other servers.** Accounts linked to another service may have their picture elsewhere, and will show an initial. Checked with a real account during implementation.
- **Rejected: a list library** for the 10,000 rows. Fixed-height rows need little code, and this avoids a dependency.
- **Rejected: background sync with live updates from the server.** The page already asks for one page at a time, which also makes stopping simple.
- **Rejected: a drawn frame sequence or video for the tape.** It would be heavier, and could not follow the real progress.

## Open questions

None.

## Approval

- [x] Design reviewed and approved. Implementation does not start until this is checked.
