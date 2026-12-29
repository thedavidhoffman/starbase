using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Starbase.Plugin.Configuration;
using Starbase.Plugin.Modules.DvdPlayer.Import;
using Starbase.Plugin.Modules.DvdPlayer.Library;

namespace Starbase.Plugin;

// Jellyfin plugin entry point.
public sealed class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public static Plugin? Instance { get; private set; }

    public Plugin(IApplicationPaths paths, IXmlSerializer serializer) : base(paths, serializer)
    {
        Directory.CreateDirectory(Path.Combine(paths.DataPath, "starbase"));
        database = new ImportPaths(paths).Database;
        using var db = database.Open();
        DatabaseSchema.Initialize(db);
        using var cmd = db.Sql("SELECT value FROM settings WHERE feature='dvd' AND setting='playback_diagnostics'");
        PlaybackDiagnosticsEnabled = (string)cmd.ExecuteScalar()! == "true";
        Instance = this;
    }

    private readonly DvdDatabase database;
    internal volatile bool PlaybackDiagnosticsEnabled;

    internal void SetPlaybackDiagnostics(bool enabled)
    {
        lock (database)
        {
            using var db = database.Open();
            db.Run("UPDATE settings SET value=$p0 WHERE feature='dvd' AND setting='playback_diagnostics'", null, enabled ? "true" : "false");
            PlaybackDiagnosticsEnabled = enabled;
        }
    }

    public IEnumerable<PluginPageInfo> GetPages() =>
    [
        new PluginPageInfo
        {
            Name = "starbase",
            DisplayName = "Starbase",
            EmbeddedResourcePath = "Starbase.Plugin.Pages.starbase.html"
        },
        new PluginPageInfo
        {
            Name = "starbase-dvd-player",
            DisplayName = "DVD Player",
            EmbeddedResourcePath = "Starbase.Plugin.Modules.DvdPlayer.Pages.dvd-player.html"
        },
        new PluginPageInfo
        {
            Name = "starbase-enhanced-collections",
            DisplayName = "Enhanced Collections",
            EmbeddedResourcePath = "Starbase.Plugin.Modules.EnhancedCollections.Pages.collections.html"
        }
    ];

    public override string Name => "Starbase";
    public override string ConfigurationFileName => "Starbase.Plugin.xml";
    public override string Description => "Extended Jellyfin features for Starfin, including DVD playback with original menus.";
    public override Guid Id => new("ddbddbdc-9b72-4e0f-90e4-24cdc178f2ee");
}
