namespace Starbase.Plugin.Modules.DvdPlayer.Configuration;

internal static class DvdNativeHost
{
    internal static string ExecutablePath { get; } = Path.Combine(
        Path.GetDirectoryName(typeof(DvdNativeHost).Assembly.Location)!,
        "dvdnav",
        OperatingSystem.IsWindows() ? "Starbase.Dvd.NativeHost.exe" : "Starbase.Dvd.NativeHost");
}
