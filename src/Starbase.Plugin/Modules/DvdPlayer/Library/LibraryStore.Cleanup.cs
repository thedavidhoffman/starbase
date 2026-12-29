using Starbase.Plugin.Modules.DvdPlayer.Import;
using Starbase.Plugin.Modules.DvdPlayer.Playback;
namespace Starbase.Plugin.Modules.DvdPlayer.Library;

public sealed partial class LibraryStore
{
    private readonly Dictionary<Guid, int> _metadataUsers = [];

    // Identification can outlive an HTTP request; prevent it recreating removed metadata.
    internal IDisposable BeginMetadata(Guid libraryId)
    {
        lock (_gate)
        {
            if (!Current().Libraries.Any(l => l.Id == libraryId && l.Enabled)) throw new ArgumentException("Library not found.");
            _metadataUsers[libraryId] = _metadataUsers.GetValueOrDefault(libraryId) + 1;
            return new MetadataLease(this, libraryId);
        }
    }
    private sealed class MetadataLease(LibraryStore owner, Guid id) : IDisposable
    {
        private bool disposed;
        public void Dispose()
        {
            lock (owner._gate)
            {
                if (disposed) return;
                disposed = true;
                if (--owner._metadataUsers[id] == 0) owner._metadataUsers.Remove(id);
            }
        }
    }

    internal void DeleteLibraryData(LibraryDeletion job)
    {
        lock (DvdGenerationPins.Gate)
        lock (_gate)
        {
            if (Current().Libraries.Any(l => l.Id == job.LibraryId)) throw new IOException("Library exists.");
            foreach (var disc in job.DiscIds)
            {
                if (FindDisc(disc) != null) continue;
                if (DvdGenerationPins.ContainsDisc(disc)) throw new IOException("Disc still in use.");
                DetachGenerated("discs", disc);
            }
            foreach (var title in job.MetadataIds)
                if (!Current().Libraries.Any(l => l.Discs.Any(d => d.MetadataId == title))) DetachGenerated("metadata", title);
        }
        foreach (var disc in job.DiscIds) GeneratedTrash.Purge(paths.Root, "discs", disc);
        foreach (var title in job.MetadataIds) GeneratedTrash.Purge(paths.Root, "metadata", title);
    }
    internal void RetireGeneration(Guid disc, Guid generation)
    {
        lock (DvdGenerationPins.Gate)
        lock (_gate)
        {
            if (DvdGenerationPins.Find(disc.ToString(), generation.ToString("N")) != null)
                throw new IOException("Generation in use.");
            using var db = Database.Open();
            using var active = db.Sql("SELECT is_active FROM dvd_manifests WHERE generation_id=$p0 AND disc_id=$p1", null, generation, disc);
            if (active.ExecuteScalar() is long flag && flag != 0) return;
            string directory = Path.Combine(paths.Root, "discs", disc.ToString("N"), generation.ToString("N"));
            ImportPaths.RejectReparseAncestors(Path.GetDirectoryName(directory)!, paths.Root);
            ImportPaths.DeleteOwnedDirectory(directory, paths.Root);
            db.Run("DELETE FROM dvd_manifests WHERE generation_id=$p0 AND disc_id=$p1 AND is_active=0", null, generation, disc);
        }
    }

    internal void RecoverOrphanTitles()
    {
        lock (_gate)
        {
            var parent = Path.Combine(paths.Root, "metadata");
            if (_metadataUsers.Count != 0 || !Directory.Exists(parent)) return;
            ImportPaths.RejectReparseAncestors(parent, paths.Root);
            var active = Current().Libraries.SelectMany(l => l.Discs).Select(d => d.MetadataId).ToHashSet();
            using var db = Database.Open();
            using var tx = db.BeginTransaction();
            foreach (var folder in Directory.EnumerateDirectories(parent))
                if (Guid.TryParseExact(Path.GetFileName(folder), "N", out var id) && !active.Contains(id))
                    DvdDatabase.Queue(db, tx, "title", id.ToString(), DateTimeOffset.UtcNow.AddHours(1), new { id });
            tx.Commit();
        }
    }

    internal void RetireTitle(Guid id)
    {
        lock (_gate)
        {
            if (Current().Libraries.Any(l => l.Discs.Any(d => d.MetadataId == id))) return;
            if (_metadataUsers.Count != 0) throw new IOException("Metadata identification in progress.");
            DetachGenerated("metadata", id);
            using var db = Database.Open();
            db.Run("DELETE FROM dvd_titles WHERE title_id=$p0 AND NOT EXISTS(SELECT 1 FROM dvd_discs WHERE title_id=$p0)", null, id);
        }
        GeneratedTrash.Purge(paths.Root, "metadata", id);
    }
    private void DetachGenerated(string category, Guid id)
    {
        string parent = Path.Combine(paths.Root, category);
        // Never traverse a replaced data/category directory into source files.
        ImportPaths.RejectReparseAncestors(parent, paths.Root);
        GeneratedTrash.Detach(paths.Root, Path.Combine(parent, id.ToString("N")), category, id);
    }

    internal void PurgeDetached()
    {
        string trash = Path.Combine(paths.Root, "trash");
        ImportPaths.RejectReparseAncestors(trash, paths.Root);
        if (!Directory.Exists(trash)) return;
        foreach (var directory in Directory.GetDirectories(trash))
        {
            string name = Path.GetFileName(directory);
            int dash = name.IndexOf('-');
            if (dash < 0 || name[..dash] is not ("discs" or "metadata" or "artwork") ||
                !Guid.TryParseExact(name[(dash + 1)..], "N", out var id)) continue;
            GeneratedTrash.Purge(paths.Root, name[..dash], id);
        }
    }

}
