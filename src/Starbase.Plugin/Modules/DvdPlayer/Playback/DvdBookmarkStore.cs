using Starbase.Plugin.Modules.DvdPlayer.Library;
using System.Security.Claims;
using System.Text.Json;
using Starbase.Plugin.Modules.DvdPlayer.Import;

namespace Starbase.Plugin.Modules.DvdPlayer.Playback;

public sealed record DvdResumeSummary(DateTimeOffset SavedUtc, int TitleNumber, double? PositionSeconds);

/// <summary>Atomic, user-owned bookmarks; live session tokens never enter persistent data.</summary>
public sealed class DvdBookmarkStore(ImportPaths paths, OperationLog log)
{
    private readonly object gate = new();
    private readonly Dictionary<(Guid User, Guid Disc), (Guid Session, Guid Playback)> writers = [];
    private sealed record Bookmark(int Version, long SourceModifiedTicks, long SourceBytes,
        DvdResumeSummary Summary, JsonElement Checkpoint, string? SourceFingerprint = null);
    public static Guid UserId(ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirst("Jellyfin-UserId")?.Value, out var id) ? id : Guid.Empty;

    private static bool ValidCheckpoint(JsonElement checkpoint)
    {
        static bool Native(JsonElement element)
        {
            if (element.ValueKind != JsonValueKind.String || !element.TryGetBytesFromBase64(out byte[]? bytes) || bytes.Length != 480) return false;
            uint Read(int offset) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset));
            if (Read(0) != 0x53464456 || Read(4) != 1) return false;
            uint hash = 2166136261;
            for (int i = 0; i < 476; i++) hash = unchecked((hash ^ bytes[i]) * 16777619);
            return hash == Read(476);
        }
        return checkpoint.ValueKind == JsonValueKind.Object && checkpoint.TryGetProperty("Version", out var version) &&
            version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out int v) && v == 1 &&
            checkpoint.TryGetProperty("TitleNumber", out var title) && title.ValueKind == JsonValueKind.Number && title.TryGetInt32(out int t) && t > 0 &&
            checkpoint.TryGetProperty("PgcPositionSeconds", out var time) && time.ValueKind == JsonValueKind.Number && time.TryGetDouble(out double seconds) && double.IsFinite(seconds) && seconds >= 0 &&
            checkpoint.TryGetProperty("Native", out var native) && Native(native) &&
            (!checkpoint.TryGetProperty("Menu", out var menu) || menu.ValueKind == JsonValueKind.Null || Native(menu));
    }

    private Bookmark? Read(Guid user, DvdDisc? disc, Lazy<DvdSourceStamp>? observation = null)
    {
        if (user == Guid.Empty || disc is null || !disc.SourceCurrent || !Guid.TryParse(disc.DiscId, out var id)) return null;
        try
        {
            using var db = paths.Database.Open();
            using var exists = db.Sql("SELECT 1 FROM dvd_bookmarks WHERE user_id=$p0 AND disc_id=$p1", null, user, id);
            if (exists.ExecuteScalar() == null) return null;
            // Source validation can block on a network share. Read the current checkpoint after it completes.
            var source = observation?.Value ?? disc.ReadSourceStamp();
            using var cmd = db.Sql("""
                SELECT source_modified_ticks,source_bytes,saved_utc,title_number,position_seconds,checkpoint,source_fingerprint
                FROM dvd_bookmarks WHERE user_id=$p0 AND disc_id=$p1
                """, null, user, id);
            using var row = cmd.ExecuteReader();
            if (!row.Read()) return null;
            var bookmark = new Bookmark(1, row.GetInt64(0), row.GetInt64(1),
                new(DvdDatabase.ParseTime(row.GetString(2)), row.GetInt32(3), row.IsDBNull(4) ? null : row.GetDouble(4)),
                JsonSerializer.Deserialize<JsonElement>(row.GetString(5)), row.Text(6));
            row.Close();
            return bookmark is { Version: 1, Summary: not null } && bookmark.SourceFingerprint == source.Fingerprint &&
                source.Fingerprint == disc.SourceFingerprint && bookmark.SourceModifiedTicks == source.ModifiedUtc.Ticks &&
                bookmark.SourceBytes == source.Bytes && bookmark.SourceModifiedTicks == disc.SourceModifiedUtc.Ticks && ValidCheckpoint(bookmark.Checkpoint)
                ? bookmark : null;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or FormatException) { return null; }
    }
    public DvdResumeSummary? Summary(Guid user, DvdDisc? disc) => Read(user, disc)?.Summary;
    internal DvdResumeSummary? Summary(Guid user, DvdDisc disc, Lazy<DvdSourceStamp> observation) => Read(user, disc, observation)?.Summary;
    public JsonElement? Load(Guid user, DvdDisc disc) => Read(user, disc)?.Checkpoint.Clone();

    public void Claim(Guid user, Guid disc, Guid session, Guid playback, bool preserve)
    {
        if (user == Guid.Empty) return;
        lock (gate)
        {
            writers[(user, disc)] = (session, playback);
            if (!preserve) Delete(user, disc);
        }
    }
    public void Clear(Guid user, Guid disc, Guid? session = null)
    {
        if (user == Guid.Empty) return;
        lock (gate)
        {
            if (session.HasValue && (!writers.TryGetValue((user, disc), out var writer) || writer.Session != session)) return;
            writers.Remove((user, disc)); Delete(user, disc);
        }
    }
    public void Release(Guid user, Guid disc, Guid session)
    {
        lock (gate) if (writers.TryGetValue((user, disc), out var writer) && writer.Session == session) writers.Remove((user, disc));
    }
    private void Delete(Guid user, Guid disc)
    {
        using var db = paths.Database.Open();
        db.Run("DELETE FROM dvd_bookmarks WHERE user_id=$p0 AND disc_id=$p1", null, user, disc);
    }
    public bool Save(Guid user, DvdDisc disc, Guid session, Guid playback, JsonElement checkpoint, bool linearTitle)
    {
        if (user == Guid.Empty || !ValidCheckpoint(checkpoint)) return false;
        DvdSourceStamp source;
        try { source = disc.ReadSourceStamp(); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return false; }
        if (source.Fingerprint != disc.SourceFingerprint || source.ModifiedUtc != disc.SourceModifiedUtc) return false;
        lock (gate)
        {
            var id = Guid.Parse(disc.DiscId);
            if (!writers.TryGetValue((user, id), out var writer) || writer != (session, playback)) return false;
            int title = checkpoint.GetProperty("TitleNumber").GetInt32();
            double position = checkpoint.GetProperty("PgcPositionSeconds").GetDouble();
            if (title <= 0 || !double.IsFinite(position) || position < 0) return false;
            using var db = paths.Database.Open();
            return db.Run("""
                INSERT INTO dvd_bookmarks(user_id,disc_id,saved_utc,title_number,position_seconds,source_fingerprint,
                    source_bytes,source_modified_ticks,checkpoint)
                SELECT $p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,$p8 WHERE EXISTS(SELECT 1 FROM dvd_discs WHERE disc_id=$p1)
                ON CONFLICT(user_id,disc_id) DO UPDATE SET saved_utc=excluded.saved_utc,title_number=excluded.title_number,
                    position_seconds=excluded.position_seconds,source_fingerprint=excluded.source_fingerprint,
                    source_bytes=excluded.source_bytes,source_modified_ticks=excluded.source_modified_ticks,checkpoint=excluded.checkpoint
                """, null, user, id, DateTimeOffset.UtcNow, title, linearTitle ? position : null, source.Fingerprint,
                    source.Bytes, source.ModifiedUtc.Ticks, checkpoint.GetRawText()) == 1;
        }
    }
    public void Reconcile(LibraryCatalog catalog)
    {
        lock (gate)
        {
            var active = catalog.Libraries.Where(l => l.Enabled).SelectMany(l => l.Discs).Select(d => d.Id).ToHashSet();
            foreach (var key in writers.Keys.Where(k => !active.Contains(k.Disc)).ToArray()) writers.Remove(key);
        }
    }
    public void Warn(Exception exception) => log.Write("WARN", "DVD resume progress could not be saved: " + exception.Message);
}
