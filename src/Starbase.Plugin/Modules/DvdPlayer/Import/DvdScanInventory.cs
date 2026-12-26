namespace Starbase.Plugin.Modules.DvdPlayer.Import;

/// <summary>Discovered sources and the limits of what their scan verified.</summary>
internal sealed class DvdScanInventory(IReadOnlyList<DvdScanSource> sources, IEnumerable<string> unverifiedPaths, IReadOnlySet<string>? ambiguous = null)
{
    private readonly HashSet<string> unverified = unverifiedPaths.Select(ImportPaths.NormalizeRelativePath).ToHashSet(ImportPaths.PathComparer);
    internal IReadOnlyList<DvdScanSource> Sources { get; } = sources;
    internal IReadOnlySet<string> RelativePaths { get; } = sources.Select(source => source.RelativePath).ToHashSet(ImportPaths.PathComparer);
    internal bool Complete => unverified.Count == 0 && !(ambiguous?.Count > 0);

    internal static DvdScanSource? SelectFolder(IEnumerable<DvdScanSource> candidates, Action<string> report)
    {
        // Multiple spellings of the manager filename still identify the same directory.
        var folders = candidates.DistinctBy(source => source.FullPath, StringComparer.Ordinal).ToArray();
        var nested = folders.Where(source => source.DataFolder is { Length: > 0 }).OrderBy(source => source.FullPath, StringComparer.Ordinal).ToArray();
        if (nested.Length <= 1) return nested.FirstOrDefault() ?? folders.Single();
        report("Ambiguous DVD directories: " + string.Join(", ", nested.Select(source => source.FullPath)));
        return null;
    }

    internal bool IsConfirmedMissing(string relativePath)
    {
        string path = ImportPaths.NormalizeRelativePath(relativePath);
        return ambiguous?.Contains(path) != true && !RelativePaths.Contains(path) && !unverified.Any(parent => IsAtOrBelow(path, parent));
    }

    internal bool IsConfirmedMissing(Library.DiscRecord disc)
    {
        if (!IsConfirmedMissing(disc.RelativePath)) return false;
        if (disc.DataFolder is null) return true;
        string movie = disc.RelativePath == "." ? "" : disc.RelativePath;
        return IsConfirmedMissing(Path.Combine(movie, disc.DataFolder, "VIDEO_TS.IFO"));
    }

    internal bool IsFullyVerified(string relativeFolder)
    {
        string folder = ImportPaths.NormalizeRelativePath(relativeFolder);
        return !unverified.Any(path => IsAtOrBelow(folder, path) || IsAtOrBelow(path, folder)) &&
            ambiguous?.Any(path => IsAtOrBelow(path, folder)) != true;
    }

    private static bool IsAtOrBelow(string path, string parent) => parent == "." || string.Equals(path, parent, ImportPaths.PathComparison) ||
        path.StartsWith(parent + Path.DirectorySeparatorChar, ImportPaths.PathComparison);
}
