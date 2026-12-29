using MediaBrowser.Common.Api;
using MediaBrowser.Common.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Starbase.Plugin.Modules.EnhancedCollections;

[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("Starbase/EnhancedCollections/Preferences/Artwork")]
public sealed class ArtworkPreferenceController(IApplicationPaths paths) : ControllerBase
{
    private readonly CollectionStore store = new(paths);
    public sealed record ArtworkPreference(string View);

    [HttpGet]
    public IActionResult Get() => new JsonResult(new { view = store.ListView() });

    [HttpPut]
    public IActionResult Set([FromBody] ArtworkPreference preference)
    {
        if (preference.View is not ("Poster" or "Thumbnail")) return BadRequest();
        store.SetListView(preference.View);
        return NoContent();
    }
}
