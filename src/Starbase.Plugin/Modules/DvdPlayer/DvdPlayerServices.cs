using Starbase.Plugin.Modules.DvdPlayer.Artwork;
using Starbase.Plugin.Modules.DvdPlayer.Library;
using Starbase.Plugin.Modules.DvdPlayer.Metadata;
using Starbase.Plugin.Modules.DvdPlayer.Playback;
using Microsoft.Extensions.DependencyInjection;
using Starbase.Plugin.Modules.DvdPlayer.Configuration;
using Starbase.Plugin.Modules.DvdPlayer.Import;

namespace Starbase.Plugin.Modules.DvdPlayer;

internal static class DvdPlayerServices
{
    internal static void AddDvdPlayer(this IServiceCollection serviceCollection)
    {
        serviceCollection.AddSingleton<ScannedDiscProvider>();
        serviceCollection.AddSingleton<IDvdDiscProvider>(s => s.GetRequiredService<ScannedDiscProvider>());
        serviceCollection.AddSingleton<Starbase.Dvd.WorkspaceCleanupCoordinator>();
        serviceCollection.AddSingleton<MenuLoopManager>();
        serviceCollection.AddSingleton<DvdFfmpegDiscovery>();
        serviceCollection.AddSingleton<DvdEncodingSettings>();
        serviceCollection.AddSingleton<DvdFilterCapabilities>();
        serviceCollection.AddHostedService(s => s.GetRequiredService<DvdFilterCapabilities>());
        serviceCollection.AddHostedService<DvdReaderWarmup>();
        serviceCollection.AddSingleton<ImportPaths>();
        serviceCollection.AddSingleton<LibraryStore>();
        serviceCollection.AddSingleton<OperationLog>();
        serviceCollection.AddSingleton<DvdBookmarkStore>();
        serviceCollection.AddSingleton<ArtworkStore>();
        serviceCollection.AddHostedService(s => s.GetRequiredService<ArtworkStore>());
        serviceCollection.AddHttpClient();
        serviceCollection.AddSingleton<MetadataStore>();
        serviceCollection.AddSingleton<IMetadataLookup, JellyfinMetadataLookup>();
        serviceCollection.AddSingleton<MetadataService>();
        serviceCollection.AddSingleton<LibraryScanner>();
        serviceCollection.AddSingleton<LibraryCleanup>();
        serviceCollection.AddHostedService(s => s.GetRequiredService<LibraryCleanup>());
        serviceCollection.AddHostedService(services => services.GetRequiredService<LibraryScanner>());
        serviceCollection.AddSingleton<DvdPlaybackSettings>(services =>
        {
            var discovery = services.GetRequiredService<DvdFfmpegDiscovery>();
            discovery.GetStatus();
            return new DvdPlaybackSettings
            {
                FfmpegProvider = () => discovery.GetStatus().Path ?? string.Empty
            };
        });
        serviceCollection.AddSingleton<DvdPlaybackSource>();
        serviceCollection.AddSingleton<DvdSessionManager>();
    }
}
