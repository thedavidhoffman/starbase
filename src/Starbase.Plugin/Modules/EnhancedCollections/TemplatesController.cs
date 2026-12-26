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

    private CollectionTemplate? Read(Guid id)
    {
        var path = files.Document(id);
        if (!System.IO.File.Exists(path)) path = files.LegacyFile(id);
        if (!System.IO.File.Exists(path)) return null;
        using var stream = System.IO.File.OpenRead(path);
        return JsonSerializer.Deserialize<CollectionTemplate>(stream, Json) ?? throw new InvalidDataException("Empty collection template");
    }

    [HttpGet]
    public IActionResult List()
    {
        lock (WriteLock)
        {
            var entries = from id in files.SavedIds().Distinct() let template = Read(id) where template is not null
                          select new { id, name = template.Name, author = template.Author };
            return new JsonResult(entries.OrderBy(t => t.name, StringComparer.OrdinalIgnoreCase).ToArray(), Json);
        }
    }

    [HttpGet("{id:guid}")]
    public IActionResult Get(Guid id)
    {
        lock (WriteLock) return Read(id) is { } template ? new JsonResult(template, Json) : NotFound();
    }

    [HttpGet("{id:guid}/images/{filename}")]
    public IActionResult Image(Guid id, string filename)
    {
        if (TemplateImage.ContentType(filename) is not { } mime) return NotFound();
        lock (WriteLock)
        {
            var path = Path.Combine(files.Folder(id), "images", filename);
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

    private static bool ValidItem(CollectionItem? item, HashSet<string> images, bool allowColumns)
    {
        if (item is null) return false;
        if (item.ImageStyle is not null && (item.Type != "image" || item.ImageStyle is not ("plain" or "card"))) return false;
        if (item.Type == "columns")
            return allowColumns && item.Text is null && item.Image is null && item.HorizontalAlign is null
                && item.Layout is ("1:2" or "1:1" or "2:1") && item.Cells is { Count: 2 }
                && item.Cells.All(c => c?.Items is not null && c.Items.All(i => ValidItem(i, images, false)));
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
        if (id == Guid.Empty || string.IsNullOrWhiteSpace(template.Name) || template.Sections is not { Count: > 0 })
            return BadRequest("A template needs a name and at least one section.");
        var images = new HashSet<string>(StringComparer.Ordinal);
        foreach (var section in template.Sections)
        {
            if (string.IsNullOrWhiteSpace(section?.Name) || section.Items is null) return BadRequest("Invalid section.");
            if (section.SectionStyle is not (null or "plain" or "card")) return BadRequest("Invalid section style.");
            if (!section.Items.All(item => ValidItem(item, images, true))) return BadRequest("Invalid block, layout, or image reference.");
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
            var current = Read(id);
            if ((current?.Revision ?? Guid.Empty) != template.Revision) return Conflict("The template has changed.");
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

            var saved = template with { Name = template.Name.Trim(), Author = template.Author.Trim(), Revision = Guid.NewGuid() };
            Directory.CreateDirectory(folder);
            if (incoming.Count > 0) Directory.CreateDirectory(Path.Combine(folder, "images"));
            var created = new List<string>();
            var temp = files.Document(id) + ".tmp";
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
                using (var stream = System.IO.File.Create(temp)) JsonSerializer.Serialize(stream, saved, Json);
                System.IO.File.Move(temp, files.Document(id), overwrite: true);
            }
            catch
            {
                foreach (var path in created) TryDelete(path);
                throw;
            }
            finally { TryDelete(temp); }

            TryDelete(files.LegacyFile(id));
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
