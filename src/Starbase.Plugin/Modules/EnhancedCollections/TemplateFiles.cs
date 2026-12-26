using MediaBrowser.Common.Configuration;

namespace Starbase.Plugin.Modules.EnhancedCollections;

internal sealed class TemplateFiles(IApplicationPaths paths)
{
    private string Root => Path.Combine(paths.DataPath, "starbase", "enhanced-collections", "templates");
    public string Folder(Guid id) => Path.Combine(Root, id.ToString("N"));
    public string LegacyFile(Guid id) => Folder(id) + ".json";
    public string Document(Guid id) => Path.Combine(Folder(id), "template.json");

    public IEnumerable<Guid> SavedIds()
    {
        if (!Directory.Exists(Root)) yield break;
        foreach (var path in Directory.EnumerateDirectories(Root))
            if (Guid.TryParseExact(Path.GetFileName(path), "N", out var id) && File.Exists(Document(id)))
                yield return id;
        foreach (var path in Directory.EnumerateFiles(Root, "*.json"))
            if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var id) && File.Exists(LegacyFile(id)))
                yield return id;
    }
}
