using Starbase.Plugin.Modules.DvdPlayer.Controllers;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Starbase.Plugin;
using Starbase.Plugin.Modules.DvdPlayer.Configuration;

static class PlaybackDiagnosticsSettingsChecks
{
    public static void Run(IApplicationPaths paths)
    {
        var serializer = new Xml();
        var plugin = new Plugin(paths, serializer);
        if (plugin.PlaybackDiagnosticsEnabled) throw new Exception("Diagnostics must default off");
        var controller = new ConfigurationController(null!) { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };
        controller.SetPlaybackDiagnostics(new(true));
        if (!plugin.PlaybackDiagnosticsEnabled) throw new Exception("Toggle did not apply immediately");
        plugin = new Plugin(paths, serializer);
        if (!plugin.PlaybackDiagnosticsEnabled) throw new Exception("Toggle did not persist");
        using var db = new Starbase.Plugin.Modules.DvdPlayer.Import.ImportPaths(paths).Database.Open();
        using var fault = db.CreateCommand();
        fault.CommandText = "CREATE TRIGGER fail_diagnostic BEFORE UPDATE OF value ON settings WHEN OLD.feature='dvd' AND OLD.setting='playback_diagnostics' BEGIN SELECT RAISE(ABORT,'test failure'); END";
        fault.ExecuteNonQuery();
        try { controller.SetPlaybackDiagnostics(new(false)); throw new Exception("Expected save failure"); }
        catch (Microsoft.Data.Sqlite.SqliteException) { }
        finally { fault.CommandText = "DROP TRIGGER fail_diagnostic"; fault.ExecuteNonQuery(); }
        if (!plugin.PlaybackDiagnosticsEnabled) throw new Exception("Failed save changed live diagnostics");
        controller.SetPlaybackDiagnostics(new(false));
        if (((ConfigurationController.DiagnosticsSettings)((JsonResult)controller.PlaybackDiagnostics()).Value!).Enabled)
            throw new Exception("Toggle did not disable");
        Console.WriteLine("PASS playback diagnostics default, persistence, live changes and failed-save rollback");
        CheckArtworkPreferences(paths);
    }

    private static void CheckArtworkPreferences(IApplicationPaths paths)
    {
        var controller = new Starbase.Plugin.Modules.EnhancedCollections.ArtworkPreferenceController(paths);
        controller.Set(new("Thumbnail"));
        var reopened = new Starbase.Plugin.Modules.EnhancedCollections.ArtworkPreferenceController(paths);
        var value = ((JsonResult)reopened.Get()).Value;
        if (System.Text.Json.JsonSerializer.SerializeToElement(value).GetProperty("view").GetString() != "Thumbnail")
            throw new Exception("Server-wide collection view was not persisted");
        controller.Set(new("Poster"));
        Console.WriteLine("PASS server-wide collection view persistence");
    }
    private sealed class Xml : IXmlSerializer
    {
        public object DeserializeFromStream(Type type, Stream stream) => new System.Xml.Serialization.XmlSerializer(type).Deserialize(stream)!;
        public void SerializeToStream(object obj, Stream stream) => new System.Xml.Serialization.XmlSerializer(obj.GetType()).Serialize(stream, obj);
        public void SerializeToFile(object obj, string file) { using var stream = File.Create(file); SerializeToStream(obj, stream); }
        public object DeserializeFromFile(Type type, string file) { using var stream = File.OpenRead(file); return DeserializeFromStream(type, stream); }
        public object DeserializeFromBytes(Type type, byte[] buffer) { using var stream = new MemoryStream(buffer); return DeserializeFromStream(type, stream); }
    }
}
