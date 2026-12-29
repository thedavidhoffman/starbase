using System.Text.Json;
using MediaBrowser.Common.Configuration;
using Microsoft.Data.Sqlite;

namespace Starbase.Plugin.Modules.EnhancedCollections;

internal sealed class CollectionStore(IApplicationPaths paths)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string root = Path.Combine(paths.DataPath, "starbase");

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(root, "starbase.db"), ForeignKeys = true
        }.ToString());
        db.Open();
        return db;
    }

    private static SqliteCommand Command(SqliteConnection db, string sql, SqliteTransaction? tx = null,
        params (string Key, object Value)[] parameters)
    {
        var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (key, value) in parameters) cmd.Parameters.AddWithValue(key, value);
        return cmd;
    }

    internal static IEnumerable<string> Images(CollectionTemplate doc) => doc.Sections.SelectMany(s => s.Items)
        .SelectMany(i => i.Cells is null ? Enumerable.Repeat(i, 1) : i.Cells.SelectMany(c => c.Items))
        .Where(i => i.Type == "image").Select(i => i.Image!);

    public CollectionTemplate? Get(Guid id)
    {
        using var db = Open();
        using var command = Command(db, """
            SELECT name,author,artwork_view,layout FROM enhanced_collections WHERE collection_id=$id
            """, null, ("$id", id.ToString()));
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        using var layout = JsonDocument.Parse(reader.GetString(3));
        var sections = layout.RootElement.GetProperty("sections").Deserialize<List<CollectionSection>>(Json)!;
        return new(reader.GetString(0), reader.GetString(1), sections, id, reader.GetString(2));
    }

    public sealed record Entry(string Id, string Name, string Author);
    public List<Entry> List()
    {
        using var db = Open();
        using var cmd = Command(db, """
            SELECT collection_id, name, author FROM enhanced_collections
            ORDER BY name COLLATE NOCASE
            """);
        using var reader = cmd.ExecuteReader();
        var entries = new List<Entry>();
        while (reader.Read()) entries.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2)));
        return entries;
    }

    public bool HasCollections()
    {
        using var db = Open();
        using var cmd = Command(db, "SELECT EXISTS(SELECT 1 FROM enhanced_collections)");
        return (long)cmd.ExecuteScalar()! != 0;
    }

    public bool ContainsAsset(Guid id, string path)
    {
        using var db = Open();
        using var cmd = Command(db, """
            SELECT 1 FROM enhanced_collection_assets WHERE collection_id=$id AND asset_path=$path
            """, null, ("$id", id.ToString()), ("$path", path));
        return cmd.ExecuteScalar() is not null;
    }

    public string ListView()
    {
        using var db = Open();
        using var cmd = Command(db, "SELECT value FROM settings WHERE feature='enhanced_collections' AND setting='collection_list_view'");
        return (string)cmd.ExecuteScalar()!;
    }

    public void SetListView(string view)
    {
        using var db = Open();
        using var cmd = Command(db, "UPDATE settings SET value=$view WHERE feature='enhanced_collections' AND setting='collection_list_view'", null, ("$view", view));
        cmd.ExecuteNonQuery();
    }

    public void Save(Guid id, CollectionTemplate template, IEnumerable<string> images)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        Write(db, tx, id, template, images);
        tx.Commit();
    }

    private static void Write(SqliteConnection db, SqliteTransaction tx, Guid id, CollectionTemplate template,
        IEnumerable<string> images)
    {
        using var upsert = Command(db, """
            INSERT INTO enhanced_collections(collection_id,name,author,artwork_view,layout) VALUES ($id,$name,$author,$view,$layout)
            ON CONFLICT(collection_id) DO UPDATE SET name=excluded.name, author=excluded.author,
                artwork_view=excluded.artwork_view, layout=excluded.layout
            """, tx, ("$id", id.ToString()), ("$name", template.Name), ("$author", template.Author),
            ("$view", template.ArtworkView), ("$layout", JsonSerializer.Serialize(new { template.Sections }, Json)));
        upsert.ExecuteNonQuery();
        using var clear = Command(db, "DELETE FROM enhanced_collection_assets WHERE collection_id=$id", tx, ("$id", id.ToString()));
        clear.ExecuteNonQuery();
        foreach (var image in images)
        {
            using var add = Command(db, "INSERT INTO enhanced_collection_assets VALUES ($id,$path)", tx,
                ("$id", id.ToString()), ("$path", image));
            add.ExecuteNonQuery();
        }
    }
}
