using System.Text.Json;
using MediaBrowser.Common.Api;
using MediaBrowser.Common.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Starbase.Plugin.Modules.EnhancedCollections;

[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[Route("Starbase/EnhancedCollections/Templates")]
public sealed class TemplatesController(IApplicationPaths paths) : ControllerBase
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly object WriteLock = new();
    private readonly TemplateFiles files = new(paths);

    private readonly CollectionStore store = new(paths);

    [HttpGet]
    public IActionResult List()
    {
        lock (WriteLock)
        {
            return new JsonResult(store.List(), Json);
        }
    }

    [HttpGet("{id:guid}")]
    public IActionResult Get(Guid id)
    {
        lock (WriteLock) return store.Get(id) is { } template ? new JsonResult(template, Json) : NotFound();
    }

    [HttpGet("Editor")]
    public IActionResult Editor() => File(typeof(TemplatesController).Assembly.GetManifestResourceStream(
        "Starbase.Plugin.Modules.EnhancedCollections.Pages.editor.html")!, "text/html; charset=utf-8");

    [HttpGet("{id:guid}/images/{filename}")]
    public IActionResult Image(Guid id, string filename)
    {
        if (TemplateImage.ContentType(filename) is not { } mime) return NotFound();
        lock (WriteLock)
        {
            var path = Path.Combine(files.Folder(id), "images", filename);
            if (!store.ContainsAsset(id, "images/" + filename)) return NotFound();
            if (!System.IO.File.Exists(path)) return NotFound();
            Response.Headers.XContentTypeOptions = "nosniff";
            return File(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete), mime);
        }
    }

    [HttpPut("{id:guid}"), Consumes("application/json")]
    public IActionResult Save(Guid id, [FromBody] CollectionTemplate template) => SaveDocument(id, template, []);

    [HttpPut("{id:guid}"), Consumes("multipart/form-data")]
    [RequestSizeLimit(128L * 1024 * 1024)]
    public async Task<IActionResult> SaveWithImages(Guid id, CancellationToken cancellationToken)
    {
        var form = await Request.ReadFormAsync(cancellationToken);
        CollectionTemplate? template;
        try { template = JsonSerializer.Deserialize<CollectionTemplate>(form["template"].ToString(), Json); }
        catch (JsonException) { return BadRequest("Invalid template JSON."); }
        return template is null ? BadRequest("Missing template.") : SaveDocument(id, template, form.Files);
    }

    private static bool ValidItem(CollectionItem? item, HashSet<string> images, bool allowColumns, HashSet<Guid>? titleIds = null)
    {
        if (item is null) return false;
        if (item.Type == "media-grid")
            return item.Columns is (null or 4 or 5 or 6) && item.Titles is not null && item.Titles.All(title => title is not null && title.ItemId != Guid.Empty
                && !string.IsNullOrWhiteSpace(title.Name) && (titleIds?.Add(title.ItemId) ?? true))
                && item.Text is null && item.Image is null && item.Layout is null && item.Cells is null && item.HorizontalAlign is null && item.ImageStyle is null;
        if (item.Titles is not null || item.Columns is not null) return false;
        if (item.ImageStyle is not null && (item.Type != "image" || item.ImageStyle is not ("plain" or "card"))) return false;
        if (item.Type == "columns")
            return allowColumns && item.Text is null && item.Image is null && item.HorizontalAlign is null
                && item.Layout is ("1:2" or "1:1" or "2:1") && item.Cells is { Count: 2 }
                && item.Cells.All(c => c?.Items is not null && c.Items.All(i => ValidItem(i, images, false, titleIds)));
        if (item.Text is null || item.Cells is not null || item.Layout is not null) return false;
        if (item.Type == "image")
        {
            if (item.HorizontalAlign is not null || !TemplateImage.ValidPath(item.Image)) return false;
            images.Add(item.Image!);
            return true;
        }
        return item.Image is null && item.Type is ("heading1" or "heading2" or "heading3" or "text")
            && item.HorizontalAlign is ("left" or "center" or "right");
    }

    private IActionResult SaveDocument(Guid id, CollectionTemplate template, IReadOnlyList<IFormFile> uploads)
    {
        if (string.IsNullOrWhiteSpace(template.Author)) return BadRequest("Enter an author to save.");
        if (template.CollectionId != id) return BadRequest("Collection identifier must match the template key.");
        if (template.ArtworkView is not ("Poster" or "Thumbnail")) return BadRequest("Unknown artwork view.");
        if (id == Guid.Empty || string.IsNullOrWhiteSpace(template.Name) || template.Sections is not { Count: > 0 })
            return BadRequest("A template needs a name and at least one section.");
        var images = new HashSet<string>(StringComparer.Ordinal);
        var titleIds = new HashSet<Guid>();
        foreach (var section in template.Sections)
        {
            if (string.IsNullOrWhiteSpace(section?.Name) || section.Items is null) return BadRequest("Invalid section.");
            if (section.SectionStyle is not (null or "plain" or "card")) return BadRequest("Invalid section style.");
            if (!section.Items.All(item => ValidItem(item, images, true, titleIds))) return BadRequest("Invalid block, layout, or duplicate title.");
        }

        var incoming = new Dictionary<string, IFormFile>(StringComparer.Ordinal);
        foreach (var file in uploads)
        {
            string relative = "images/" + file.FileName;
            if (!images.Contains(relative) || !incoming.TryAdd(relative, file) || !TemplateImage.MatchesFormat(file))
                return BadRequest("Upload a PNG, JPEG, or WebP image of up to 16 MiB.");
        }

        lock (WriteLock)
        {
            var current = store.Get(id);
            var folder = files.Folder(id);
            var previousImages = new HashSet<string>(StringComparer.Ordinal);
            if (current is not null)
                foreach (var item in current.Sections.SelectMany(s => s.Items)) ValidItem(item, previousImages, true);
            foreach (var relative in images)
            {
                if (incoming.ContainsKey(relative))
                {
                    if (previousImages.Contains(relative)) return BadRequest("Existing template images cannot be overwritten.");
                }
                else if (!previousImages.Contains(relative) || !System.IO.File.Exists(Path.Combine(folder, relative)))
                    return BadRequest("A referenced template image is missing.");
            }

            var saved = template with { Name = template.Name.Trim(), Author = template.Author.Trim() };
            if (incoming.Count > 0) Directory.CreateDirectory(Path.Combine(folder, "images"));
            var created = new List<string>();
            try
            {
                foreach (var (relative, file) in incoming)
                {
                    var path = Path.Combine(folder, relative);
                    // An interrupted save can leave an unreferenced file at this path.
                    using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
                    created.Add(path);
                    file.CopyTo(output);
                }
                store.Save(id, saved, images);
            }
            catch
            {
                foreach (var path in created) TryDelete(path);
                throw;
            }
            foreach (var relative in previousImages.Except(images)) TryDelete(Path.Combine(folder, relative));
            return new JsonResult(saved, Json);
        }
    }

    private static void TryDelete(string path)
    {
        try { System.IO.File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
