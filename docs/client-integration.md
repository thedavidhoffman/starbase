# Client integration

Use the [OpenAPI specification](openapi.yaml) for endpoint and object definitions.
Authenticate every request with Jellyfin's `Authorization: MediaBrowser ...` header,
including images, playlists and segments. Resolve returned paths relative to the
configured server base URL, preserving any base path such as `/jellyfin`.

## Migrate the Starfin frontend

Use these routes relative to the configured Jellyfin server base URL.

| Area | Frontend routing change |
| --- | --- |
| Plugin discovery | Point the authenticated startup request to `GET /Starbase/Info`. This replaces both the original `/Starfin/Dvd/Info` and the intermediate `/Starbase/Dvd/Info`. |
| DVD Player | Change hardcoded DVD module paths from `/Starfin/Dvd/...` to `/Starbase/Dvd/...`. For example, open the catalog with `GET /Starbase/Dvd/Libraries` and load filter choices with `GET /Starbase/Dvd/Filters`. |
| Enhanced Collections | The module prefix is `/Starbase/EnhancedCollections`. Its current routes serve the admin editor. List templates with `GET /Starbase/EnhancedCollections/Templates`, read or save one with `GET` or `PUT` at `/Starbase/EnhancedCollections/Templates/{id}`, and fetch its images at `GET /Starbase/EnhancedCollections/Templates/{id}/images/{filename}`. |

Both module prefixes require a resource suffix. For DVD artwork, manifests,
sessions, and media, resolve server-supplied paths against the Jellyfin base URL
once. Those paths already include the module prefix. Read module flags from
discovery and ignore unfamiliar module keys.

| Previous discovery field or lookup | New field | Frontend use |
| --- | --- | --- |
| `version` | `version` | Display the loaded Starbase plugin version. |
| `homeImageTag` | `modules.dvd.libraryImageTag` | Build the versioned DVD home artwork URL. |
| `capabilities.videoFilters.state` | `modules.dvd.videoFiltersAvailable` | Read a JSON boolean to decide whether to offer filter controls. |
| DVD catalog lookup for card visibility | `modules.dvd.hasContent` | Show the DVD library card when an enabled library contains a visible title. |
| Enhanced Collections content lookup | `modules.enhancedCollections.hasContent` | Record whether the server has any saved templates. |

Evaluate each module independently. A successful response with both flags false
means Starbase is installed and both modules are empty. The client decides which
cards it can open. A saved template sets the Enhanced Collections flag to true
even on a client that has no collection screen. The template editor endpoints
require administrator access; ordinary home-screen discovery uses only `/Starbase/Info`.

Use the opaque, URL-encoded `libraryImageTag` to request
`Starbase/Dvd/Images/Home?tag=<libraryImageTag>&width=600`. The tag tracks the
source artwork. HTTP ETags identify the served bytes, including resizing. Fetch
`Starbase/Dvd/Libraries` when the user opens DVDs, then use the supplied artwork
and poster paths.

Offer DVD filter controls when `videoFiltersAvailable` is true. A pending or
unsuccessful filter check returns false. For the detailed probe state and filter
catalog, request `Starbase/Dvd/Filters`.

Allow a three-second client timeout for discovery. A 404 can indicate an
unavailable plugin, an older build, or an incorrect base path. Handle 401/403
as authentication or access errors and 5xx or network failures as server or
connectivity errors.

Example discovery response

```json
{
  "timestamp": "2026-12-25T15:30:00Z",
  "version": "0.1.0",
  "modules": {
    "dvd": {
      "hasContent": true,
      "libraryImageTag": "default-<sha256>",
      "videoFiltersAvailable": true
    },
    "enhancedCollections": {
      "hasContent": false
    }
  }
}
```

## Verify the migration

- Sign in to a server configured under `/jellyfin`. Verify the request goes to
  `/jellyfin/Starbase/Info` and the home screen loads without a DVD catalog request.
- Use a visible DVD title with filters unavailable. Verify the DVD card opens the
  library and filter controls are hidden. With filters available, verify the
  controls appear.
- Use an empty DVD library and one saved collection template. Verify the client
  reads DVD content as false and Enhanced Collections content as true independently.
- Refresh discovery after changing DVD home artwork. Verify the image request
  uses the new `libraryImageTag`; an updated response timestamp alone should keep
  the same artwork URL.
- Open a DVD library, select a disc, navigate its original menu, and play a title.
  Confirm that the playlist and segments load, a playback command works, and
  leaving the disc releases the session. Check that DVD requests use the new
  prefix and preserve the configured Jellyfin base path throughout.

## Library browsing

Fetch `/Starbase/Dvd/Libraries` when the user opens DVDs. Each enabled library
supplies its name, ID, artwork path and detail path. A configured server folder is
one library; nested folders do not create library navigation levels.

The library detail response's `titles` array sorts disc entries by metadata title
or disc name, ignoring case. For equal titles, earlier premiere dates come first
and entries with an unknown premiere date come last. Group entries
with the same non-null `metadataId` into one title card, preserving each disc's ID,
`discNumber`, `sideNumber` and `manifestPath`. Treat entries without a metadata ID
as separate discs. The catalog's `titleCount` counts visible discs, not grouped cards.

Use metadata name/year when present and supplied `posterPath` values for posters.
Metadata and posters may be unavailable; retain a disc-name and placeholder fallback.
Library entries expose nullable `premiereDate` for release-date sorting (series
premiere for TV, not DVD edition release). Fall back to `year` when missing without
inventing a displayed month/day. The nested `metadata` is a lightweight summary.
Fetch the entry's `metadataPath` only when full title information is needed; its
response includes `details` and an `artwork` map of tagged relative title-image URLs.
See [title metadata and artwork](title-metadata.md).
Use supplied paths rather than constructing image tags; append `width` when needed.
Use each library's `artworkPath` for a multi-library chooser. A single-library client
can open its contents directly. See [artwork](artwork.md) for resizing and cache tags.

## Enhanced Collections section styles

Read the optional `section-style` field on each template section. A missing
value or `"plain"` places the contents directly on the page background.
For `"card"`, group the section's contents in one rounded panel with a subtle
background, inner padding, and a uniform border. The 3 px selection line is
an editor control. Apply each image's own `image-style` independently.

## Opening a DVD

Fetch the selected disc's manifest and inspect playback availability and session
capabilities. Start a native session using `session.startPath`; do not interpret
static scanner command bytes or infer playback actions from title numbers.

Follow the [session lifecycle](native-sessions.md), [transport controls](transport-controls.md),
[return-to-menu behavior](return-to-menu.md), and [automatic-action rules](menu-auto-action.md).
Keep heartbeats running while paused or on menus. Start media once per playback ID,
discard stale events, and release the session when leaving the DVD.

Continue refreshing session status while a menu is displayed: a timed DVD prompt
can advance without a button press. The server follows the authored continuation
after the menu's presentation interval; clients must not synthesize a button press
or send playback completion for a menu preview. Looping menus and indefinite
choices remain displayed. Button requests retain the normal session revision checks.
Use the snapshot's `automaticContinuation.timerId` and `expiresUtc`, together with
`serverTimeUtc`, for a display-only countdown. The descriptor is explicitly null
when inactive. Timing may arrive in a later revision of the same menu; update the
countdown without restarting its media. See [session timing](native-sessions.md#state-and-rendering)
for deadline semantics and the distinction from finite/indefinite still screens.

## Administration and access

Folder configuration, scans, identification, uploads and logs require elevated
Jellyfin access. Ordinary client discovery and playback require authentication.
Configured DVD libraries are currently plugin-wide; the plugin does not apply
Jellyfin's ordinary per-library user restrictions to these separate DVD libraries.

Metadata identification applies to the shared title group. Scans run on the server
and continue after the configuration page closes. Artwork uploads are independent
of ISO scans and use stable library IDs.

Saving folder removal deletes the library/disc records and queues deletion of
generated disc assets, unshared title metadata/images and custom library artwork.
Source folders/ISOs and Home artwork are preserved. The library is immediately
absent from discovery; locked-file cleanup retries at startup and every five
minutes. Removal returns 409 while any scan is active, or while that library has
an active DVD session or title metadata write. Re-adding the folder creates a new
library ID and requires scanning. Previously disabled legacy records are not
automatically purged by this change.
