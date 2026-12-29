using Microsoft.Data.Sqlite;

namespace Starbase.Plugin;

internal static class DatabaseSchema
{
    internal static void Initialize(SqliteConnection db)
    {
        using var tx = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "PRAGMA user_version";
        long version = (long)command.ExecuteScalar()!;
        if (version == 1) return;
        if (version != 0) throw new InvalidDataException($"Unsupported Starbase database version {version}.");

        using var stream = typeof(DatabaseSchema).Assembly.GetManifestResourceStream("Starbase.Plugin.Database.schema-v1.sql")
            ?? throw new InvalidOperationException("Starbase database schema is missing.");
        using var reader = new StreamReader(stream);
        command.CommandText = reader.ReadToEnd();
        command.ExecuteNonQuery();
        tx.Commit();
    }
}
