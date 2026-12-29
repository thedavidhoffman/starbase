using Microsoft.Data.Sqlite;
using System.Globalization;
using System.Text.Json;

namespace Starbase.Plugin.Modules.DvdPlayer.Library;

internal sealed class DvdDatabase(string file, bool isolated)
{
    private readonly object initGate = new();
    private bool initialized;
    internal readonly SemaphoreSlim WorkAvailable = new(0, 1);
    internal void Wake()
    {
        try { WorkAvailable.Release(); } catch (SemaphoreFullException) { }
    }

    public SqliteConnection Open()
    {
        if (isolated) Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, ForeignKeys = true, Pooling = !isolated }.ToString());
        try
        {
            db.Open();
            if (isolated)
                lock (initGate)
                {
                    if (!initialized)
                    {
                        DatabaseSchema.Initialize(db);
                        initialized = true;
                    }
                }
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    internal static string Time(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
    internal static DateTimeOffset ParseTime(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
    internal static void Queue(SqliteConnection db, SqliteTransaction tx, string kind, string key, DateTimeOffset when, object payload)
    {
        db.Run("""
            INSERT INTO dvd_pending_cleanup(cleanup_id,kind,eligible_after_utc,payload) VALUES($p0,$p1,$p2,$p3)
            ON CONFLICT(cleanup_id) DO NOTHING
            """, tx, kind + "/" + key, kind, Time(when), JsonSerializer.Serialize(payload, LibraryStore.Json));
    }
}

internal static class DvdSql
{
    internal static SqliteCommand Sql(this SqliteConnection db, string sql, SqliteTransaction? tx = null, params object?[] values)
    {
        var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        for (int i = 0; i < values.Length; i++)
            cmd.Parameters.AddWithValue("$p" + i, values[i] switch
            {
                null => DBNull.Value, Guid id => id.ToString("D"), DateTimeOffset time => DvdDatabase.Time(time), var value => value
            });
        return cmd;
    }
    internal static int Run(this SqliteConnection db, string sql, SqliteTransaction? tx = null, params object?[] values)
    {
        using var cmd = db.Sql(sql, tx, values);
        return cmd.ExecuteNonQuery();
    }
    internal static string? Text(this SqliteDataReader row, int index) => row.IsDBNull(index) ? null : row.GetString(index);
}
