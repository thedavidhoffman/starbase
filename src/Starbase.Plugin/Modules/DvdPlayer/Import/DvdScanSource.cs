namespace Starbase.Plugin.Modules.DvdPlayer.Import;

/// <summary>A catalog location and the physical ISO or DVD data directory it resolves to.</summary>
internal record DvdScanSource
{
    private readonly string root;
    internal string RelativePath { get; }
    internal string FullPath { get; }
    internal string? DataFolder { get; }
    internal bool IsFolder => DataFolder is not null;
    internal string Name { get; }

    internal DvdScanSource(string root, string relativePath, string? dataFolder)
    {
        this.root = root;
        RelativePath = ImportPaths.NormalizeRelativePath(relativePath);
        DataFolder = dataFolder;
        string movie = Path.GetFullPath(Path.Combine(root, RelativePath));
        if (!(IsFolder && relativePath == ".") && !ImportPaths.Within(movie, root))
            throw new InvalidDataException("DVD path leaves the configured library.");
        if (dataFolder is { Length: > 0 } && !dataFolder.Equals("VIDEO_TS", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Invalid DVD data folder.");
        FullPath = dataFolder is { Length: > 0 } ? Path.Combine(movie, dataFolder) : movie;
        Name = IsFolder ? new DirectoryInfo(movie).Name : Path.GetFileNameWithoutExtension(movie);
    }

    internal static DvdScanSource FromPath(string root, string file) => new(root, Path.GetRelativePath(root, file), null);
    internal virtual DvdSourceStamp ReadStamp(IEnumerable<TitleSet>? titleSets = null)
    {
        var snapshot = Capture();
        if (titleSets != null) snapshot.ValidateTitles(titleSets);
        return snapshot.Stamp;
    }
    internal DvdSourceSnapshot Capture()
    {
        if (IsFolder) ImportPaths.RejectReparseAncestors(FullPath, root);
        return DvdSourceSnapshot.Capture(FullPath, IsFolder);
    }
}
