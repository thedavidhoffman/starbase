# DVD schema for starbase.db

The DVD module uses six tables in the plugin's existing SQLite database. Each library owns titles, and each title owns one or more discs. Discs belonging to the same title share metadata and artwork. Each disc has its own scan generations and user bookmarks. Media assets stay on disk.

Store event timestamps in `<event>_utc` columns as fixed-width UTC text, for example `2026-12-28T14:05:09.123Z`. Preserve `source_modified_ticks` as an integer in both disc and bookmark records so source comparisons retain their original precision.

## Libraries

Each row represents a configured DVD source directory. Adding a folder creates a row. Removing a library queues cleanup and removes its catalog entries in one transaction. The SQLite cutover starts with an empty DVD catalog. Re-add folders and scan them. Existing JSON catalogs, generated assets, manual matches and bookmarks remain in the legacy data directory and are not imported. Enhanced Collections stay in the same database.

```sql
CREATE TABLE dvd_libraries (
    library_id              TEXT PRIMARY KEY NOT NULL,
    source_path             TEXT NOT NULL,
    last_scan_completed_utc TEXT,
    artwork_path            TEXT
);
```

## Titles

Each local title belongs to one library. Find a known disc by source-relative path using platform path comparison before assigning a local title. Derive each library display name from its source path. A title can remain unmatched until provider identification succeeds. The library screen can query the display name, year, title type (`Movie` or `Series` when identified), and match status directly. The metadata object holds provider IDs, synopsis, cast, matching details, and title artwork references.

```sql
CREATE TABLE dvd_titles (
    title_id     TEXT PRIMARY KEY NOT NULL,
    library_id   TEXT NOT NULL REFERENCES dvd_libraries(library_id),
    name         TEXT NOT NULL,
    year         INTEGER,
    title_type   TEXT,
    match_status TEXT NOT NULL DEFAULT 'unmatched',
    metadata     TEXT NOT NULL DEFAULT '{}' CHECK (json_type(metadata) = 'object'),
    updated_utc  TEXT NOT NULL
);

CREATE INDEX dvd_titles_by_name ON dvd_titles(name COLLATE NOCASE);
CREATE INDEX dvd_titles_by_library ON dvd_titles(library_id);
```

## Discs

Each ISO or DVD folder has a stable disc ID and a required title ID. During discovery, the scanner uses folders and filenames to find or create the local title and saves the disc in the same transaction. Rescans retain the title assignment for recognized discs. To list a library's discs, join `dvd_discs` to `dvd_titles` on `title_id` and filter by `dvd_titles.library_id`.

`relative_path` locates the source within its library. Preserve the scanner's distinction between a null `data_folder` for an ISO, an empty value for a flat DVD folder, and a named data folder.

```sql
CREATE TABLE dvd_discs (
    disc_id               TEXT PRIMARY KEY NOT NULL,
    title_id              TEXT NOT NULL REFERENCES dvd_titles(title_id),
    name                  TEXT NOT NULL,
    relative_path         TEXT NOT NULL,
    data_folder           TEXT,
    disc_number           INTEGER,
    side_number           INTEGER,
    source_fingerprint    TEXT,
    source_bytes          INTEGER CHECK (source_bytes >= 0),
    source_modified_ticks INTEGER,
    scan_state            TEXT NOT NULL DEFAULT 'pending',
    scan_error            TEXT,
    navigation_status     TEXT,
    completed_utc         TEXT
);

CREATE INDEX dvd_discs_by_title ON dvd_discs(title_id, disc_number, side_number);
```

## Manifests

Each row represents one published scan generation. The manifest object holds the DVD navigation structure and an inventory of generated files, including their relative paths, sizes, and hashes. The asset directory is derived from the disc and generation IDs. Read the IFO hash from the published manifest.

The scanner verifies a new generation's files first, then switches the active manifest in a short transaction. If a scan fails, the previous generation remains playable. Retired assets become eligible for cleanup when playback releases them.

```sql
CREATE TABLE dvd_manifests (
    generation_id      TEXT PRIMARY KEY NOT NULL,
    disc_id            TEXT NOT NULL REFERENCES dvd_discs(disc_id) ON DELETE CASCADE,
    generated_utc      TEXT NOT NULL,
    is_active          INTEGER NOT NULL DEFAULT 0 CHECK (is_active IN (0, 1)),
    processing_profile TEXT,
    navigation_profile TEXT,
    manifest           TEXT NOT NULL CHECK (json_type(manifest) = 'object')
);

CREATE UNIQUE INDEX dvd_one_active_manifest
    ON dvd_manifests(disc_id) WHERE is_active = 1;
```

## Bookmarks

Each Jellyfin user gets one resume point per disc. `title_number` identifies the authored title on the DVD. `position_seconds` is an optional display value. Playback restores the native navigation state from `checkpoint` after verifying that the source still matches. Capture and validate the checkpoint before opening the write transaction.

```sql
CREATE TABLE dvd_bookmarks (
    user_id               TEXT NOT NULL,
    disc_id               TEXT NOT NULL REFERENCES dvd_discs(disc_id) ON DELETE CASCADE,
    saved_utc             TEXT NOT NULL,
    title_number          INTEGER NOT NULL CHECK (title_number > 0),
    position_seconds      REAL CHECK (position_seconds >= 0),
    source_fingerprint    TEXT,
    source_bytes          INTEGER NOT NULL CHECK (source_bytes >= 0),
    source_modified_ticks INTEGER NOT NULL,
    checkpoint            TEXT NOT NULL CHECK (json_type(checkpoint) = 'object'),
    PRIMARY KEY (user_id, disc_id)
);
```

## Pending cleanup

A cleanup operation can outlive its catalog row. Its payload identifies the retired assets or generated directories so the worker can resume after a restart. Before deleting files, the worker checks active use and verifies that each target is within a plugin-owned directory.

```sql
CREATE TABLE dvd_pending_cleanup (
    cleanup_id         TEXT PRIMARY KEY NOT NULL,
    kind               TEXT NOT NULL,
    eligible_after_utc TEXT NOT NULL,
    payload            TEXT NOT NULL CHECK (json_type(payload) = 'object')
);

CREATE INDEX dvd_cleanup_by_time ON dvd_pending_cleanup(eligible_after_utc);
```

One worker recovers interrupted work at startup. Queue retirements with the catalog change and wake the worker after commit. It waits for the earliest due job, or indefinitely when empty. Retired artwork and metadata have a one-hour grace period. Recheck references and playback pins before deletion and retry busy files after five minutes.

## Settings

The shared `settings` table uses `(feature, setting)` as its primary key. Values are text with a declared type of `text` or `bool`. Boolean values are `true` or `false`.

The startup script seeds `enhanced_collections.collection_list_view` with `Poster` and `dvd.playback_diagnostics` with `false`. Uploading custom DVD home artwork creates `dvd.home_artwork_path`. Resetting the artwork deletes that row.

The [version 1 startup script](../src/Starbase.Plugin/Database/schema-v1.sql) creates all tables and records the baseline in SQLite's `user_version`.
