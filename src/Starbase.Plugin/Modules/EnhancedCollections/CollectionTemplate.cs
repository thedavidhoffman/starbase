using System.Text.Json.Serialization;

namespace Starbase.Plugin.Modules.EnhancedCollections;

public sealed record CollectionTemplate(
    [property: JsonPropertyOrder(0)] string Name,
    [property: JsonPropertyOrder(1)] string Author,
    [property: JsonPropertyOrder(5)] List<CollectionSection> Sections,
    [property: JsonPropertyOrder(2)] Guid CollectionId,
    [property: JsonPropertyOrder(4)] string ArtworkView = "Poster");
public sealed record CollectionTitle(Guid ItemId, string Name, string? TmdbId = null, string? ImdbId = null);
public sealed record CollectionSection(List<CollectionItem> Items, string? Name = null)
{
    [JsonPropertyName("section-style"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SectionStyle { get; init; }
}
public sealed record CollectionCell(List<CollectionItem> Items);
public sealed record CollectionItem(string Type, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Text = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Image = null)
{
    [JsonPropertyName("horizontal-align"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? HorizontalAlign { get; init; } = Type is "image" or "columns" or "media-grid" ? null : "left";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CollectionTitle>? Titles { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Columns { get; init; }
    [JsonPropertyName("image-style"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ImageStyle { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Layout { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CollectionCell>? Cells { get; init; }
}
