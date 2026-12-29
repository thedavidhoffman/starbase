CREATE TABLE settings (
    feature TEXT NOT NULL,
    setting TEXT NOT NULL,
    value   TEXT NOT NULL,
    type    TEXT NOT NULL CHECK (type IN ('text', 'bool')),
    PRIMARY KEY (feature, setting),
    CHECK (type <> 'bool' OR value IN ('true', 'false'))
);

INSERT INTO settings (feature, setting, value, type) VALUES
    ('enhanced_collections', 'collection_list_view', 'Poster', 'text'),
    ('dvd', 'playback_diagnostics', 'false', 'bool');

CREATE TABLE enhanced_collections (
    collection_id TEXT PRIMARY KEY NOT NULL,
    name TEXT NOT NULL CHECK(length(trim(name)) > 0),
    author TEXT NOT NULL CHECK(length(trim(author)) > 0),
    artwork_view TEXT NOT NULL DEFAULT 'Poster' CHECK(artwork_view IN ('Poster','Thumbnail')),
    layout TEXT NOT NULL CHECK(json_valid(layout) AND json_type(layout) = 'object'
        AND json_type(layout,'$.sections') IS 'array')
);
CREATE TABLE enhanced_collection_assets (
    collection_id TEXT NOT NULL REFERENCES enhanced_collections(collection_id) ON DELETE CASCADE,
    asset_path TEXT NOT NULL,
    PRIMARY KEY(collection_id, asset_path)
);

CREATE TABLE dvd_libraries (
    library_id              TEXT PRIMARY KEY NOT NULL,
    source_path             TEXT NOT NULL,
    last_scan_completed_utc TEXT,
    artwork_path            TEXT
);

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

CREATE TABLE dvd_pending_cleanup (
    cleanup_id         TEXT PRIMARY KEY NOT NULL,
    kind               TEXT NOT NULL,
    eligible_after_utc TEXT NOT NULL,
    payload            TEXT NOT NULL CHECK (json_type(payload) = 'object')
);

CREATE INDEX dvd_cleanup_by_time ON dvd_pending_cleanup(eligible_after_utc);

PRAGMA user_version = 1;
