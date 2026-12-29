using Starbase.Plugin.Modules.DvdPlayer.Import;
using Starbase.Plugin.Modules.DvdPlayer.Artwork;
using Starbase.Plugin.Modules.DvdPlayer.Metadata;
using Starbase.Plugin.Modules.DvdPlayer.Playback;
using Microsoft.Extensions.Hosting;
using System.Text.Json;

namespace Starbase.Plugin.Modules.DvdPlayer.Library;

public sealed class LibraryCleanup(LibraryStore libraries, ArtworkStore artwork, OperationLog log, MetadataStore metadata, DvdBookmarkStore? bookmarks = null) : BackgroundService
{
    private readonly object gate = new();
    public void Request() => libraries.Database.Wake();

    private sealed record Job(string Key, string Kind, DateTimeOffset Due, JsonElement Payload);
    private Job? Next()
    {
        using var db = libraries.Database.Open();
        using var cmd = db.Sql("SELECT cleanup_id,kind,eligible_after_utc,payload FROM dvd_pending_cleanup ORDER BY eligible_after_utc,cleanup_id LIMIT 1");
        using var row = cmd.ExecuteReader();
        return row.Read() ? new(row.GetString(0), row.GetString(1), DvdDatabase.ParseTime(row.GetString(2)),
            JsonSerializer.Deserialize<JsonElement>(row.GetString(3))) : null;
    }

    public void Reconcile() => Drain(CancellationToken.None);

    private TimeSpan Drain(CancellationToken token)
    {
        lock (gate)
        {
            while (!token.IsCancellationRequested)
            {
                var job = Next();
                if (job == null) return Timeout.InfiniteTimeSpan;
                var delay = job.Due - DateTimeOffset.UtcNow;
                if (delay > TimeSpan.Zero) return delay > TimeSpan.FromDays(1) ? TimeSpan.FromDays(1) : delay;
                try
                {
                    switch (job.Kind)
                    {
                        case "library":
                            var deletion = job.Payload.Deserialize<LibraryDeletion>(LibraryStore.Json)!;
                            libraries.DeleteLibraryData(deletion);
                            artwork.DeleteRemovedLibrary(deletion.LibraryId);
                            bookmarks?.Reconcile(libraries.Read());
                            break;
                        case "generation":
                            libraries.RetireGeneration(job.Payload.GetProperty("discId").GetGuid(), job.Payload.GetProperty("generation").GetGuid());
                            break;
                        case "title":
                            libraries.RetireTitle(job.Payload.GetProperty("id").GetGuid());
                            break;
                        case "artwork":
                            artwork.Retire(job.Payload.GetProperty("path").GetString()!);
                            break;
                        case "title-art":
                            var title = job.Payload.GetProperty("id").GetGuid();
                            metadata.PruneArtwork(title);
                            if (metadata.Read(title)?.RetiredArtwork.GetValueOrDefault(job.Payload.GetProperty("file").GetString()!)
                                == job.Payload.GetProperty("retired").GetDateTimeOffset())
                                throw new IOException("Title artwork still awaiting retirement.");
                            break;
                        default: throw new InvalidDataException("Unknown cleanup kind " + job.Kind);
                    }
                    using var db = libraries.Database.Open();
                    db.Run("DELETE FROM dvd_pending_cleanup WHERE cleanup_id=$p0 AND eligible_after_utc=$p1", null, job.Key, job.Due);
                }
                catch (Exception e)
                {
                    log.Write("WARN", $"DVD cleanup will retry {job.Key}: {e.Message}");
                    using var db = libraries.Database.Open();
                    db.Run("UPDATE dvd_pending_cleanup SET eligible_after_utc=$p1 WHERE cleanup_id=$p0", null, job.Key, DateTimeOffset.UtcNow.AddMinutes(5));
                }
            }
            return Timeout.InfiniteTimeSpan;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        bool recovered = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan delay;
            try
            {
                if (!recovered)
                {
                    libraries.PurgeDetached();
                    libraries.RecoverOrphanTitles();
                    artwork.Reconcile();
                    foreach (var id in libraries.Read().Libraries.SelectMany(l => l.Discs).Select(d => d.MetadataId).OfType<Guid>().Distinct())
                        metadata.PruneArtwork(id);
                    recovered = true;
                }
                delay = Drain(stoppingToken);
            }
            catch (Exception e)
            {
                log.Write("WARN", "DVD cleanup will retry: " + e.Message);
                delay = TimeSpan.FromMinutes(5);
            }
            await libraries.Database.WorkAvailable.WaitAsync(delay, stoppingToken);
        }
    }
}
