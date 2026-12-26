using MediaBrowser.Model.Plugins;
namespace Starbase.Plugin.Configuration;
// Library definitions are persisted by LibraryStore. Old demo XML fields are ignored.
public sealed class PluginConfiguration : BasePluginConfiguration
{
    public bool EnablePlaybackDiagnostics { get; set; }
}
