using System.Text.Json;

namespace Starbase.Plugin.Modules.DvdPlayer.Library;

public interface IDvdDiscProvider { DvdDisc? Find(string discId); bool IsAvailable(string discId) => Find(discId) is not null; }

public sealed class DvdDisc(string id, string name, string sourcePath, DateTime sourceModifiedUtc,
    bool sourceCurrent, string generation, JsonElement manifest, Func<string, Stream?> openAsset)
{
    internal Import.DvdScanSource? Source { get; init; }
    internal IReadOnlyList<TitleSet>? FolderTitleSets { get; init; }
    internal string? SourceFingerprint { get; init; }
    internal DvdSourceStamp ReadSourceStamp() => Source?.ReadStamp(FolderTitleSets) ?? DvdSourceStamp.Read(SourcePath, false);
    public string DiscId { get; } = id;
    public string Name { get; } = name;
    public string SourcePath { get; } = sourcePath;
    public DateTime SourceModifiedUtc { get; } = sourceModifiedUtc;
    public bool SourceCurrent { get; } = sourceCurrent;
    public string Generation { get; } = generation;
    public JsonElement Manifest { get; } = manifest;
    public string Route => $"Starbase/Dvd/Discs/{DiscId}";
    public Stream? OpenAsset(string name) => openAsset(name);
}

