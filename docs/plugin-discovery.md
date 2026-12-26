# Plugin discovery

Call `GET {serverBaseUrl}/Starbase/Info` after Jellyfin authentication. Preserve
the configured base path, for example `/jellyfin/Starbase/Info`. Any authenticated
user can retrieve the JSON response. The server sends `Cache-Control: no-store`.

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

The timestamp is the UTC time the server generated the response. The version is
the loaded plugin assembly's three-part version, as shown on the About page.

For the route migration, field mapping, and end-to-end playback checklist, see the
[frontend integration guide](client-integration.md#migrate-the-starfin-frontend).
