using System.Text.Json;
using Microsoft.Data.Sqlite;
using Starbase.Plugin.Modules.DvdPlayer.Import;
using Starbase.Plugin.Modules.DvdPlayer.Metadata;

namespace Starbase.Plugin.Modules.DvdPlayer.Library;

public sealed partial class LibraryStore
{
    // Only the administrator's detailed disc records expose the manifest's IFO hash.
    internal LibraryCatalog ReadConfigurationCatalog() => Load(includeIfoHashes: true);

    private LibraryCatalog Load(bool includeIfoHashes = false)
    {
        var catalog = new LibraryCatalog();
        using var db = Database.Open();
        using var tx = db.BeginTransaction(deferred: true);
        using (var cmd = db.Sql("SELECT library_id,source_path,last_scan_completed_utc FROM dvd_libraries", tx))
        using (var row = cmd.ExecuteReader())
            while (row.Read())
            {
                var definition = new LibraryDefinition(row.GetGuid(0), row.GetString(1));
                catalog.Libraries.Add(new() { Id = definition.Id, Path = definition.Path, Name = definition.Name,
                    LastScanUtc = row.Text(2) is string scan ? DvdDatabase.ParseTime(scan) : null });
            }
        var libraries = catalog.Libraries.ToDictionary(l => l.Id);
        var hashColumn = includeIfoHashes ? "json_extract(m.manifest,'$.disc.ifoSha256')" : "NULL";
        using var discs = db.Sql($"""
            SELECT t.library_id,d.disc_id,d.title_id,d.name,d.relative_path,d.data_folder,d.disc_number,d.side_number,
                   d.source_fingerprint,d.source_bytes,d.source_modified_ticks,d.scan_state,d.scan_error,d.navigation_status,
                   d.completed_utc,m.generation_id,m.processing_profile,m.navigation_profile,{hashColumn}
            FROM dvd_discs d JOIN dvd_titles t USING(title_id)
            LEFT JOIN dvd_manifests m ON m.disc_id=d.disc_id AND m.is_active=1
            """, tx);
        using var r = discs.ExecuteReader();
        while (r.Read())
        {
            var id = r.GetGuid(1);
            libraries[r.GetGuid(0)].Discs.Add(new() { Id = id, MetadataId = r.GetGuid(2), Name = r.GetString(3),
                RelativePath = r.GetString(4), DataFolder = r.Text(5), DiscNumber = r.IsDBNull(6) ? null : r.GetInt32(6),
                SideNumber = r.IsDBNull(7) ? null : r.GetInt32(7), SourceFingerprint = r.Text(8),
                SourceBytes = r.IsDBNull(9) ? 0 : r.GetInt64(9), SourceModifiedUtc = new(r.IsDBNull(10) ? 0 : r.GetInt64(10), DateTimeKind.Utc),
                State = r.GetString(11), Error = r.Text(12), NavigationStatus = r.Text(13),
                CompletedUtc = r.Text(14) is string time ? DvdDatabase.ParseTime(time) : null,
                ManifestPath = r.IsDBNull(15) ? null : $"discs/{id:N}/{r.GetGuid(15):N}/manifest.json",
                ProcessingProfile = r.Text(16), NavigationProfile = r.Text(17), IfoSha256 = r.Text(18) });
        }
        return catalog;
    }

    private void PersistCatalog(LibraryCatalog next, ImportedDiscManifest? publish = null)
    {
        var old = Current().Libraries.ToDictionary(l => l.Id);
        // Large navigation manifests are serialized before taking SQLite's writer lock.
        var manifestJson = publish == null ? null : JsonSerializer.Serialize(publish, Json);
        using var db = Database.Open();
        using var tx = db.BeginTransaction();
        var retained = next.Libraries.Select(library => library.Id).ToHashSet();
        foreach (var removed in old.Values.Where(library => !retained.Contains(library.Id)))
        {
            if (!next.PendingDeletions.Any(job => job.LibraryId == removed.Id))
                next.PendingDeletions.Add(new(removed.Id, removed.Name, removed.Discs.Select(d => d.Id).ToArray(), []));
        }
        foreach (var job in next.PendingDeletions)
        {
            using var titles = db.Sql("SELECT title_id FROM dvd_titles WHERE library_id=$p0", tx, job.LibraryId);
            using var rows = titles.ExecuteReader();
            var ids = new List<Guid>();
            while (rows.Read()) ids.Add(rows.GetGuid(0));
            rows.Close();
            DvdDatabase.Queue(db, tx, "library", job.LibraryId.ToString(), DateTimeOffset.UtcNow, job with { MetadataIds = ids.ToArray() });
            db.Run("DELETE FROM dvd_discs WHERE title_id IN(SELECT title_id FROM dvd_titles WHERE library_id=$p0)", tx, job.LibraryId);
            db.Run("DELETE FROM dvd_titles WHERE library_id=$p0", tx, job.LibraryId);
            db.Run("DELETE FROM dvd_libraries WHERE library_id=$p0", tx, job.LibraryId);
        }
        foreach (var library in next.Libraries)
        {
            old.TryGetValue(library.Id, out var previous);
            if (previous is null || previous.Path != library.Path || previous.LastScanUtc != library.LastScanUtc)
                db.Run("""
                    INSERT INTO dvd_libraries(library_id,source_path,last_scan_completed_utc) VALUES($p0,$p1,$p2)
                    ON CONFLICT(library_id) DO UPDATE SET source_path=excluded.source_path,last_scan_completed_utc=excluded.last_scan_completed_utc
                    """, tx, library.Id, library.Path, library.LastScanUtc);
            var existing = previous?.Discs.ToDictionary(d => d.Id) ?? [];
            var folders = DvdTitleGrouping.ReadCollectionFolders(library);
            foreach (var disc in library.Discs)
            {
                if (existing.Remove(disc.Id, out var before) && before == disc && publish?.Id != disc.Id) continue;
                var identity = DvdTitleGrouping.Identity(library.Id, disc, folders);
                disc.MetadataId ??= identity.Id;
                var metadata = new DvdMetadata { Id = disc.MetadataId.Value, Name = identity.Name, QueryName = identity.Name,
                    Year = identity.Year, QueryYear = identity.Year, UpdatedUtc = DateTimeOffset.UtcNow };
                db.Run("""
                    INSERT INTO dvd_titles(title_id,library_id,name,year,metadata,updated_utc) VALUES($p0,$p1,$p2,$p3,$p4,$p5)
                    ON CONFLICT(title_id) DO NOTHING
                    """, tx, metadata.Id, library.Id, metadata.Name, metadata.Year, JsonSerializer.Serialize(metadata, Json), metadata.UpdatedUtc);
                db.Run("""
                    INSERT INTO dvd_discs(disc_id,title_id,name,relative_path,data_folder,disc_number,side_number,source_fingerprint,
                        source_bytes,source_modified_ticks,scan_state,scan_error,navigation_status,completed_utc)
                    VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,$p8,$p9,$p10,$p11,$p12,$p13)
                    ON CONFLICT(disc_id) DO UPDATE SET title_id=excluded.title_id,name=excluded.name,relative_path=excluded.relative_path,
                        data_folder=excluded.data_folder,disc_number=excluded.disc_number,side_number=excluded.side_number,
                        source_fingerprint=excluded.source_fingerprint,source_bytes=excluded.source_bytes,source_modified_ticks=excluded.source_modified_ticks,
                        scan_state=excluded.scan_state,scan_error=excluded.scan_error,navigation_status=excluded.navigation_status,completed_utc=excluded.completed_utc
                    """, tx, disc.Id, disc.MetadataId, disc.Name, disc.RelativePath, disc.DataFolder, disc.DiscNumber, disc.SideNumber,
                    disc.SourceFingerprint, disc.SourceBytes, disc.SourceModifiedUtc.Ticks, disc.State, disc.Error, disc.NavigationStatus, disc.CompletedUtc);
                if (before?.MetadataId != disc.MetadataId)
                    db.Run("DELETE FROM dvd_pending_cleanup WHERE cleanup_id=$p0", tx, "title/" + disc.MetadataId);
                if (publish?.Id == disc.Id) Publish(db, tx, disc, publish, manifestJson!);
            }
            foreach (var removed in existing.Keys) db.Run("DELETE FROM dvd_discs WHERE disc_id=$p0", tx, removed);
        }
        foreach (var (id, time) in next.RetiredMetadata)
            if (!next.Libraries.Any(l => l.Discs.Any(d => d.MetadataId == id)))
                DvdDatabase.Queue(db, tx, "title", id.ToString(), time.AddHours(1), new { id });
        tx.Commit();
        if (next.PendingDeletions.Count != 0 || next.RetiredMetadata.Count != 0 || publish != null) Database.Wake();
    }

    private static Guid Generation(DiscRecord disc) =>
        Guid.ParseExact(Path.GetFileName(Path.GetDirectoryName(disc.ManifestPath!))!, "N");

    private static void Publish(SqliteConnection db, SqliteTransaction tx, DiscRecord disc, ImportedDiscManifest manifest, string json)
    {
        using var active = db.Sql("SELECT generation_id FROM dvd_manifests WHERE disc_id=$p0 AND is_active=1", tx, disc.Id);
        if (active.ExecuteScalar() is string old)
        {
            db.Run("UPDATE dvd_manifests SET is_active=0 WHERE generation_id=$p0", tx, old);
            DvdDatabase.Queue(db, tx, "generation", old, DateTimeOffset.UtcNow, new { discId = disc.Id, generation = Guid.Parse(old) });
        }
        db.Run("""
            INSERT INTO dvd_manifests(generation_id,disc_id,generated_utc,is_active,processing_profile,navigation_profile,manifest)
            VALUES($p0,$p1,$p2,1,$p3,$p4,$p5)
            """, tx, Generation(disc), disc.Id, manifest.GeneratedUtc, manifest.ProcessingProfile, manifest.NavigationProfile, json);
    }

    internal ImportedDiscManifest Manifest(DiscRecord disc, bool verifyFiles = false)
    {
        using var db = Database.Open();
        using var cmd = db.Sql("SELECT manifest FROM dvd_manifests WHERE generation_id=$p0 AND disc_id=$p1", null, Generation(disc), disc.Id);
        var json = cmd.ExecuteScalar() as string ?? throw new InvalidDataException("Published DVD manifest is missing.");
        return ImportedDiscManifest.Parse(json, Path.GetDirectoryName(ResolveDataFile(disc.ManifestPath!))!, verifyFiles);
    }
}
