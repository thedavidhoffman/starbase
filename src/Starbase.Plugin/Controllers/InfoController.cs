using Starbase.Plugin.Modules.DvdPlayer.Artwork;
using Starbase.Plugin.Modules.DvdPlayer.Configuration;
using Starbase.Plugin.Modules.DvdPlayer.Library;
using Starbase.Plugin.Modules.EnhancedCollections;
using MediaBrowser.Common.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Starbase.Plugin.Controllers;

[ApiController]
[Authorize]
[Route("Starbase/Info")]
public sealed class InfoController(LibraryStore libraries, ArtworkStore artwork, DvdFilterCapabilities filters, IApplicationPaths paths) : ControllerBase
{
    [HttpGet]
    public IActionResult GetInfo()
    {
        Response.Headers.CacheControl = "no-store";
        var dvd = new
        {
            hasContent = libraries.HasVisibleTitles(),
            libraryImageTag = artwork.HomeImageTag,
            videoFiltersAvailable = filters.GetStatus().State == "available"
        };
        var enhancedCollections = new
        {
            hasContent = new CollectionStore(paths).HasCollections()
        };
        return new JsonResult(new
        {
            timestamp = DateTime.UtcNow,
            version = typeof(Plugin).Assembly.GetName().Version!.ToString(3),
            modules = new { dvd, enhancedCollections }
        });
    }
}
