using Starbase.Dvd;
using Starbase.Plugin.Modules.DvdPlayer.Artwork;
using Starbase.Plugin.Modules.DvdPlayer.Library;
using Starbase.Plugin.Modules.DvdPlayer.Metadata;
using Starbase.Plugin.Modules.DvdPlayer.Playback;
using Starbase.Plugin.Modules.DvdPlayer.Import;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json.Nodes;

namespace Starbase.Plugin.Modules.DvdPlayer.Controllers;

[ApiController]
[Authorize]
[Route("Starbase/Dvd")]
public sealed class LibraryController(ScannedDiscProvider provider, DvdPlaybackSource playback, MetadataStore metadata, ArtworkStore artwork, DvdSessionManager? sessions = null, DvdBookmarkStore? bookmarks = null) : ControllerBase
{
    [HttpGet("Libraries")]
    public IActionResult Libraries() => new JsonResult(new
    {
        schemaVersion = DvdSchemaVersion.LibraryCatalogV1,
        artworkPath = artwork.Get(null).ImagePath,
        libraries = provider.Catalog().LibrariesByName().Where(l => l.Enabled).Select(l => new
        {
            id = l.Id, name = l.Name, artworkPath = artwork.Get(l.Id).ImagePath,
            libraryPath = $"Starbase/Dvd/Libraries/{l.Id:D}",
            titleCount = l.Discs.Count(ScannedDiscProvider.IsVisible)
        }).ToArray()
    }, LibraryStore.Json);

    [HttpGet("Libraries/{libraryId:guid}")]
    public IActionResult Library(Guid libraryId)
    {
        Response.Headers.CacheControl = "private, no-store";
        Guid user = DvdBookmarkStore.UserId(User);
        var library = provider.Catalog().Libraries.FirstOrDefault(l => l.Enabled && l.Id == libraryId);
        if (library is null) return NotFound();
        var titles = library.Discs.Where(ScannedDiscProvider.IsVisible).ToArray();
        var summaries = titles.Where(d => d.MetadataId.HasValue).Select(d => d.MetadataId!.Value).Distinct()
            .ToDictionary(id => id, id => metadata.Summary(id));
        bool helperAvailable = sessions?.Available == true;
        return new JsonResult(new
        {
            schemaVersion = 1, id = library.Id, name = library.Name, artworkPath = artwork.Get(library.Id).ImagePath,
            titles = titles.Select(d => new { Disc = d, Metadata = d.MetadataId is Guid id ? summaries.GetValueOrDefault(id) : null, Definition = provider.Find(d.Id.ToString("D")) }).Select(entry =>
            {
                var status = LibraryStatus(entry.Definition, helperAvailable, playback, bookmarks, user);
                return new
                {
                    id = entry.Disc.Id, name = entry.Disc.Name, year = entry.Metadata?.Year ?? entry.Disc.Year, posterPath = entry.Metadata?.PosterPath,
                    metadataId = entry.Disc.MetadataId, metadata = entry.Metadata, discNumber = entry.Disc.DiscNumber, sideNumber = entry.Disc.SideNumber,
                    premiereDate = entry.Metadata?.PremiereDate,
                    metadataPath = entry.Metadata is null ? null : $"Starbase/Dvd/Titles/{entry.Disc.MetadataId:D}/Metadata",
                    manifestPath = $"Starbase/Dvd/Discs/{entry.Disc.Id:D}/Manifest",
                    navigationStatus = entry.Definition?.Manifest.GetProperty("navigationStatus").GetString() ?? "unavailable", state = entry.Disc.State,
                    playbackAvailable = status.Available,
                    userData = new { resume = System.Text.Json.JsonSerializer.SerializeToElement(status.Resume, LibraryStore.Json) }
                };
            })
            .OrderBy(entry => entry.metadata?.Name ?? entry.name, StringComparer.InvariantCultureIgnoreCase)
            .ThenBy(entry => entry.premiereDate is null)
            .ThenBy(entry => entry.premiereDate)
            .ToArray()
        }, LibraryStore.Json);
    }

    internal static (bool Available, DvdResumeSummary? Resume) LibraryStatus(DvdDisc? disc, bool helperAvailable,
        DvdPlaybackSource playback, DvdBookmarkStore? bookmarks, Guid user)
    {
        if (disc is null) return (false, null);
        var observation = new Lazy<DvdSourceStamp>(disc.ReadSourceStamp);
        return (helperAvailable && playback.IsAvailable(disc, observation), bookmarks?.Summary(user, disc, observation));
    }

    [HttpGet("Titles/{metadataId:guid}/Metadata")]
    public IActionResult TitleMetadata(Guid metadataId)
    {
        if (!provider.Catalog().Libraries.Any(l => l.Enabled && l.Discs.Any(d => ScannedDiscProvider.IsVisible(d) && d.MetadataId == metadataId))) return NotFound();
        var value = metadata.View(metadataId);
        return value is null ? NotFound() : new JsonResult(value, LibraryStore.Json);
    }

    [HttpGet("Discs/{discId:guid}/Manifest")]
    public IActionResult Manifest(Guid discId)
    {
        var disc = provider.Find(discId.ToString("D"));
        if (disc is null) return NotFound();
        var manifest = JsonNode.Parse(disc.Manifest.GetRawText())!;
        var record = provider.Catalog().Libraries.Where(l => l.Enabled).SelectMany(l => l.Discs)
            .FirstOrDefault(d => d.Id == discId && ScannedDiscProvider.IsVisible(d));
        if (record is null) return NotFound();
        manifest["metadataId"] = record.MetadataId?.ToString("D");
        manifest["metadata"] = System.Text.Json.JsonSerializer.SerializeToNode(metadata.View(record.MetadataId), LibraryStore.Json);
        manifest["discNumber"] = record.DiscNumber;
        manifest["sideNumber"] = record.SideNumber;
        manifest["playbackAvailable"] = sessions?.Available == true && playback.IsAvailable(disc);
        manifest["session"] = new JsonObject
        {
            ["schemaVersion"] = DvdSchemaVersion.SessionV1, ["startPath"] = $"{disc.Route}/Sessions",
            ["supportsChapterStart"] = false, ["supportsAudioSelection"] = true,
            // DVD-menu-selected overlays are burned into video; this does not
            // advertise an independent client subtitle picker.
            ["supportsSeeking"] = false, ["supportsSubtitles"] = true,
            ["supportsInfoText"] = true, ["requiresHeartbeat"] = true
        };
        return new JsonResult(manifest, LibraryStore.Json);
    }

    [HttpGet("Discs/{discId:guid}/Assets/{generation}/{fileName}")]
    [HttpHead("Discs/{discId:guid}/Assets/{generation}/{fileName}")]
    public IActionResult Asset(Guid discId, string generation, string fileName)
    {
        var disc = provider.Find(discId.ToString("D"));
        if (disc is null) return NotFound();
        if (disc.Generation != generation) disc = DvdGenerationPins.Find(discId.ToString("D"), generation);
        if (disc is null) return NotFound();
        var stream = disc.OpenAsset(fileName);
        if (stream is null) return NotFound();
        Response.Headers.CacheControl = "private, max-age=3600";
        return File(stream, ScannedDiscProvider.AssetContentType(fileName), enableRangeProcessing: true);
    }
}
