using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Starbase.Plugin.Modules.EnhancedCollections;

internal static class CollectionTemplateChecks
{
    public static async Task Run(HttpClient client, string dataPath)
    {
        const string root = "/jellyfin/Starbase/EnhancedCollections/Templates";
        var id = Guid.NewGuid();
        string path = $"{root}/{id}";
        var template = new CollectionTemplate("Film series", "Editor", [new([new("heading2", "Part II") { HorizontalAlign = "center" }, new("text", "Synopsis")], "Header")], id);
        using var denied = await client.PutAsJsonAsync(path, template);
        if (denied.StatusCode != HttpStatusCode.Unauthorized) throw new Exception("Anonymous template save was accepted");
        client.DefaultRequestHeaders.Add("X-Test-User", "admin");
        try
        {
            await CheckDiscovery(client, expected: false);
            await CheckImageStorage(client, root, dataPath, template);
            using var unbound = await client.PutAsJsonAsync(path, new { template.Name, template.Author, template.Sections });
            if (unbound.StatusCode != HttpStatusCode.BadRequest) throw new Exception("Unbound template was accepted");
            using var invalid = await client.PutAsJsonAsync(path, template with { Sections = [] });
            if (invalid.StatusCode != HttpStatusCode.BadRequest) throw new Exception("Template saved without a section");
            using var unnamed = await client.PutAsJsonAsync(path, template with { Sections = [new([], " ")] });
            if (unnamed.StatusCode != HttpStatusCode.BadRequest) throw new Exception("Template saved with an unnamed section");
            using var invalidStyle = await client.PutAsJsonAsync(path, template with { Sections = [template.Sections[0] with { SectionStyle = "unknown" }] });
            if (invalidStyle.StatusCode != HttpStatusCode.BadRequest) throw new Exception("Template accepted invalid section style");
            foreach (var author in new string?[] { null, "", " \t " })
            {
                using var rejected = await client.PutAsJsonAsync(path, template with { Author = author! });
                if (rejected.StatusCode != HttpStatusCode.BadRequest) throw new Exception("Template saved with a blank author");
            }
            using var missing = await client.PutAsJsonAsync(path, new { template.Name, template.Sections });
            if (missing.StatusCode != HttpStatusCode.BadRequest) throw new Exception("Template saved without an author");
            using var invalidAlign = await client.PutAsJsonAsync(path, template with {
                Sections = [new([new("text", "Synopsis") { HorizontalAlign = "middle" }], "Header")]
            });
            if (invalidAlign.StatusCode != HttpStatusCode.BadRequest) throw new Exception("Template accepted invalid alignment");
            using var saved = await client.PutAsJsonAsync(path, template with { Author = "  Editor  ", Sections = [template.Sections[0] with { SectionStyle = "card" }] });
            saved.EnsureSuccessStatusCode();
            using var wire = JsonDocument.Parse(await saved.Content.ReadAsStringAsync());
            var blocks = wire.RootElement.GetProperty("sections")[0].GetProperty("items");
            if (blocks[0].GetProperty("horizontal-align").GetString() != "center" ||
                blocks[1].GetProperty("horizontal-align").GetString() != "left")
                throw new Exception("Template JSON lost horizontal alignment");
            var loaded = await client.GetFromJsonAsync<CollectionTemplate>(path);
            if (loaded?.Sections.Single().SectionStyle != "card") throw new Exception("Saved section lost its card style");
            if (loaded?.Name != template.Name || loaded.Author != template.Author ||
                loaded.Sections.Single().Name != "Header" || !loaded.Sections.Single().Items.SequenceEqual(template.Sections.Single().Items))
                throw new Exception("Saved template lost metadata or ordered content");
            using var overwrite = await client.PutAsJsonAsync(path, template);
            overwrite.EnsureSuccessStatusCode();
            using var edited = await client.PutAsJsonAsync(path, loaded with { Name = "Updated series" });
            edited.EnsureSuccessStatusCode();
            var list = await client.GetFromJsonAsync<JsonElement>(root);
            if (!list.EnumerateArray().Any(t => t.GetProperty("name").GetString() == "Updated series" && t.GetProperty("author").GetString() == "Editor"))
                throw new Exception("Template picker did not receive updated name and author");
            await CheckCollectionMediaGrid(client, root);
            await CheckDiscovery(client, expected: true);
            Console.WriteLine("PASS SQLite collection persistence, validation, authorization and last-save-wins");
        }
        finally { client.DefaultRequestHeaders.Remove("X-Test-User"); }
    }

    private static async Task CheckCollectionMediaGrid(HttpClient client, string root)
    {
        var collectionId = Guid.NewGuid();
        var path = $"{root}/{collectionId}";
        var title = new CollectionTitle(Guid.NewGuid(), "First film", "1234", "tt1234567");
        var grid = new CollectionItem("media-grid") { Titles = [title], Columns = 6 };
        var columns = new CollectionItem("columns") { Layout = "1:1", Cells = [new([grid]), new([])] };
        var template = new CollectionTemplate("My films", "Editor", [new([columns], "Titles")],
            collectionId, "Thumbnail");
        using var mismatch = await client.PutAsJsonAsync($"{root}/{Guid.NewGuid()}", template);
        if (mismatch.StatusCode != HttpStatusCode.BadRequest) throw new Exception("Collection ID mismatch was accepted");
        using var saved = await client.PutAsJsonAsync(path, template);
        saved.EnsureSuccessStatusCode();
        var loaded = await client.GetFromJsonAsync<CollectionTemplate>(path);
        if (loaded?.CollectionId != collectionId || loaded.ArtworkView != "Thumbnail" ||
            loaded.Sections[0].Items[0].Cells?[0].Items[0].Columns != 6 ||
            loaded.Sections[0].Items[0].Cells?[0].Items[0].Titles?.Single() != title)
            throw new Exception("Collection template lost its media grid or artwork setting");
        using var duplicate = await client.PutAsJsonAsync(path, loaded with { Sections = [new([columns,grid], "Titles")] });
        if (duplicate.StatusCode != HttpStatusCode.BadRequest) throw new Exception("Duplicate title in separate grids was accepted");
    }

    private static async Task CheckDiscovery(HttpClient client, bool expected)
    {
        var info = await client.GetFromJsonAsync<JsonElement>("/jellyfin/Starbase/Info");
        if (info.GetProperty("modules").GetProperty("enhancedCollections").GetProperty("hasContent").GetBoolean() != expected)
            throw new Exception($"Expected enhanced collections discovery hasContent to be {expected}");
    }

    private static async Task CheckImageStorage(HttpClient client, string root, string dataPath, CollectionTemplate template)
    {
        var id = Guid.NewGuid();
        template = template with { CollectionId = id };
        var route = $"{root}/{id}";
        var folder = Path.Combine(dataPath, "starbase", "enhanced-collections", "templates", id.ToString("N"));
        var legacy = folder + ".json";
        var filename = Guid.NewGuid().ToString("N") + ".png";
        var image = new CollectionItem("image", "Bond poster.png", "images/" + filename);
        var bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+j4wAAAABJRU5ErkJggg==");
        try
        {
            using var initial = await client.PutAsJsonAsync(route, template);
            initial.EnsureSuccessStatusCode();
            var old = await client.GetFromJsonAsync<CollectionTemplate>(route);
            if (old?.Name != template.Name) throw new Exception("Saved collection could not be opened from SQLite");
            var withImage = template with { Sections = [new([image], "Header")] };
            using var multipart = new MultipartFormDataContent();
            multipart.Add(JsonContent.Create(withImage), "template");
            multipart.Add(new ByteArrayContent(bytes), "images", filename);
            using var result = await client.PutAsync(route, multipart);
            result.EnsureSuccessStatusCode();
            var saved = await result.Content.ReadFromJsonAsync<CollectionTemplate>() ?? throw new Exception("Missing saved document");
            if (File.Exists(legacy) || File.Exists(Path.Combine(folder, "template.json")) ||
                !File.ReadAllBytes(Path.Combine(folder, image.Image!)).SequenceEqual(bytes))
                throw new Exception("Template and image were not stored together");
            if (!(await client.GetByteArrayAsync(route + "/" + image.Image)).SequenceEqual(bytes))
                throw new Exception("Stored image did not round trip");
            image = image with { ImageStyle = "card" };
            var columns = new CollectionItem("columns") {
                Layout = "1:2", Cells = [new([image]), new([new("text", "Biography") { HorizontalAlign = "right" }])]
            };
            using var arranged = await client.PutAsJsonAsync(route, saved with { Sections = [new([columns], "Header")] });
            arranged.EnsureSuccessStatusCode();
            saved = await client.GetFromJsonAsync<CollectionTemplate>(route) ?? throw new Exception("Missing layout");
            var row = saved.Sections.Single().Items.Single();
            if (row.Layout != "1:2" || row.Cells?[0].Items.Single() != image || row.Cells[1].Items.Single().HorizontalAlign != "right")
                throw new Exception("Layout lost its image or text alignment");
            var nested = columns with { Cells = [new([columns]), new([])] };
            using var rejected = await client.PutAsJsonAsync(route, saved with { Sections = [new([nested], "Header")] });
            if (rejected.StatusCode != HttpStatusCode.BadRequest) throw new Exception("Nested columns were accepted");
            using var remove = await client.PutAsJsonAsync(route, template);
            remove.EnsureSuccessStatusCode();
            using var deleted = await client.GetAsync(route + "/" + image.Image);
            if (deleted.StatusCode != HttpStatusCode.NotFound) throw new Exception("Removed template image still exists");
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
