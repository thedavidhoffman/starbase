using MediaBrowser.Common.Configuration;

namespace Starbase.Plugin.Modules.EnhancedCollections;

internal sealed class TemplateFiles(IApplicationPaths paths)
{
    private string Root => Path.Combine(paths.DataPath, "starbase", "enhanced-collections", "templates");
    public string Folder(Guid id) => Path.Combine(Root, id.ToString("N"));
}
