using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Starbase.Plugin.Controllers;

[ApiController]
[AllowAnonymous]
[Route("Starbase/Images")]
[ResponseCache(Duration = 86400)]
public sealed class FeatureImagesController : ControllerBase
{
    [HttpGet("starbase-banner.png")]
    public IActionResult Banner() => Image("starbase-banner.png");

    [HttpGet("starfin-roku-card.png")]
    public IActionResult StarfinRokuCard() => Image("starfin-roku-card.png");

    [HttpGet("dvd-player-banner-tall.png")]
    public IActionResult DvdPlayerTallBanner() => Image("dvd-player-banner-tall.png");

    [HttpGet("dvd-player-banner.png")]
    public IActionResult DvdPlayerBanner() => Image("dvd-player-banner.png");

    [HttpGet("dvd-player-banner-beta.png")]
    public IActionResult DvdPlayerBetaBanner() => Image("dvd-player-banner-beta.png");

    [HttpGet("enhanced-collections-banner-tall.png")]
    public IActionResult EnhancedCollectionsTallBanner() => Image("enhanced-collections-banner-tall.png");

    [HttpGet("enhanced-collections-banner.png")]
    public IActionResult EnhancedCollectionsBanner() => Image("enhanced-collections-banner.png");

    [HttpGet("dvd-player-card.png")]
    public IActionResult DvdPlayerCard() => Image("dvd-player-card.png");

    [HttpGet("enhanced-collections-card.png")]
    public IActionResult EnhancedCollectionsCard() => Image("enhanced-collections-card.png");

    [HttpGet("more-coming-soon.png")]
    public IActionResult MoreComingSoon() => Image("more-coming-soon.png");

    private FileStreamResult Image(string name) =>
        File(typeof(Plugin).Assembly.GetManifestResourceStream("Starbase.Plugin.Assets." + name)!, "image/png");
}
