using System.Text.Json.Serialization;

namespace Starbase.Plugin.Modules.EnhancedCollections;

public sealed record CollectionTemplate(string Name, string Author, List<CollectionSection> Sections, Guid Revision);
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
    public string? HorizontalAlign { get; init; } = Type is "image" or "columns" ? null : "left";
    [JsonPropertyName("image-style"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ImageStyle { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Layout { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CollectionCell>? Cells { get; init; }
}
