using Starbase.Plugin.Modules.DvdPlayer.Import;
using Starbase.Plugin.Modules.DvdPlayer.Library;
using System.Text.Json.Nodes;

// Existing client tests deliberately use small discs. Supply the persisted scan
// envelope explicitly so those fixtures exercise the same validated contract.
static class ImportFixture
{
    internal static ImportedDiscManifest Load(string path, Guid id)
    {
        var node = JsonNode.Parse(File.ReadAllText(path))!;
        node["id"] = id;
        return ImportedDiscManifest.Parse(node.ToJsonString(), Path.GetDirectoryName(path)!, false);
    }

    internal static void Publish(LibraryStore store, Guid library, DiscRecord disc)
    {
        disc.ManifestPath = $"discs/{disc.Id:N}/{Guid.NewGuid():N}/manifest.json";
        var manifest = new ImportedDiscManifest { Id = disc.Id, LibraryId = library, SchemaVersion = ImportedDiscManifest.CurrentSchema,
            Disc = new() { SourceFileName = "fixture.iso", VolumeLabel = "", IfoSha256 = new string('0', 64) }, Assets = [] };
        store.Update(c => c.Libraries.Single(l => l.Id == library).Discs.Add(disc), manifest);
    }

    internal static void Write(string path, string json)
    {
        var root = JsonNode.Parse(json)!.AsObject();
        root["schemaVersion"] ??= ImportedDiscManifest.CurrentSchema;
        var disc = root["disc"]!.AsObject();
        disc["sourceFileName"] ??= "fixture.iso"; disc["volumeLabel"] ??= "";
        disc["ifoSha256"] ??= new string('0', 64);
        foreach (var key in new[] { "titles", "titleSets", "menuAssets", "videoManagerMenus" }) disc[key] ??= new JsonArray();
        foreach (var menu in disc["menuAssets"]!.AsArray()) menu!["sourceFile"] ??= "VIDEO_TS/VIDEO_TS.VOB";
        File.WriteAllText(path, root.ToJsonString());
    }
}
