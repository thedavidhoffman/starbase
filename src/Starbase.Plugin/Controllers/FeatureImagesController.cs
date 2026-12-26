using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Starbase.Plugin.Controllers;

[ApiController]
[AllowAnonymous]
[Route("Starbase/Images")]
[ResponseCache(Duration = 86400)]
public sealed class FeatureImagesController : ControllerBase
{
    [HttpGet("starbase-page-banner.png")]
    public IActionResult Banner() => Image("starbase-page-banner.png");

    [HttpGet("dvd-player-banner.png")]
    public IActionResult DvdPlayerBanner() => Image("dvd-player-banner.png");

    [HttpGet("enhanced-collections-banner.png")]
    public IActionResult EnhancedCollectionsBanner() => Image("enhanced-collections-banner.png");

    [HttpGet("dvd-player.png")]
    public IActionResult DvdPlayer() => Image("dvd-player.png");

    [HttpGet("dvd-player-lunar.png")]
    public IActionResult DvdPlayerLunar() => Image("dvd-player-lunar.png");

    [HttpGet("enhanced-collections.png")]
    public IActionResult EnhancedCollections() => Image("enhanced-collections.png");

    [HttpGet("more-coming-soon.png")]
    public IActionResult MoreComingSoon() => Image("more-coming-soon.png");

    private FileStreamResult Image(string name) =>
        File(typeof(Plugin).Assembly.GetManifestResourceStream("Starbase.Plugin.Assets." + name)!, "image/png");
}
