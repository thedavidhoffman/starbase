using DiscUtils.Udf;
using System.Text.RegularExpressions;

namespace Starbase.Dvd;

internal interface IDvdFiles : IDisposable
{
    IEnumerable<string> Names { get; }
    string VolumeLabel { get; }
    bool Exists(string name);
    Stream Open(string name);
}

internal sealed class IsoDvdFiles : IDvdFiles
{
    private readonly FileStream iso;
    private readonly UdfReader udf;
    public IsoDvdFiles(string path)
    {
        iso = File.OpenRead(path);
        try { udf = new(iso); }
        catch { iso.Dispose(); throw; }
    }
    public IEnumerable<string> Names => udf.GetFiles(@"\VIDEO_TS").Select(name => name.Replace('\\', '/').Split('/')[^1]);
    public string VolumeLabel => udf.VolumeLabel ?? "";
    public bool Exists(string name) => udf.FileExists(@"\VIDEO_TS\" + name);
    public Stream Open(string name) => udf.OpenFile(@"\VIDEO_TS\" + name, FileMode.Open, FileAccess.Read);
    public void Dispose() { udf.Dispose(); iso.Dispose(); }
}

internal sealed class DvdFolderFiles(string path) : IDvdFiles
{
    private readonly Dictionary<string, FileInfo> files = Inventory(path);
    internal DvdSourceStamp Stamp => DvdSourceStamp.FromFiles(files);

    internal void ValidateTitles(IEnumerable<TitleSet> sets)
    {
        foreach (var set in sets)
        {
            var cells = set.ProgramChains.SelectMany(chain => chain.Cells);
            long requiredSectors = cells.Select(cell => 1L + Math.Max(cell.FirstSector, cell.LastSector)).DefaultIfEmpty().Max();
            if (requiredSectors == 0) continue;
            long sectors = 0;
            string? firstMissing = null;
            for (int part = 1; part <= 9; part++)
            {
                string name = $"VTS_{set.Number:00}_{part}.VOB";
                if (!files.TryGetValue(name, out var file)) { firstMissing ??= name; continue; }
                if (firstMissing != null) throw new InvalidDataException($"Title set {set.Number} is missing {firstMissing} before {name}.");
                if (file.Length == 0 || file.Length % 2048 != 0) throw new InvalidDataException($"Title set {set.Number} contains an incomplete {name}.");
                sectors += file.Length / 2048;
            }
            if (sectors < requiredSectors)
                throw new InvalidDataException($"Title set {set.Number} requires {requiredSectors} sectors but its title VOBs contain {sectors}.");
        }
    }

    private static Dictionary<string, FileInfo> Inventory(string path)
    {
        var directory = new DirectoryInfo(path);
        if (!directory.Exists) throw new DirectoryNotFoundException(path);
        if (directory.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Linked DVD folder: " + path);
        var result = new Dictionary<string, FileInfo>(StringComparer.Ordinal);
        foreach (var entry in directory.EnumerateFileSystemInfos())
        {
            string name = entry.Name.ToUpperInvariant();
            if (name == "VIDEO_TS" && entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Linked DVD folder: " + entry.FullName);
            if (!Regex.IsMatch(name, @"^(VIDEO_TS|VTS_[0-9]{2}_[0-9])\.(IFO|BUP|VOB)$")) continue;
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint) || entry is not FileInfo file)
                throw new IOException("Expected a regular DVD file: " + entry.FullName);
            if (!result.TryAdd(name, file)) throw new IOException("Ambiguous DVD filename: " + file.Name);
        }
        if (!result.ContainsKey("VIDEO_TS.IFO")) throw new FileNotFoundException("DVD folder is missing VIDEO_TS.IFO.", path);
        return result;
    }
    public IEnumerable<string> Names => files.Keys;
    public string VolumeLabel => "";
    public bool Exists(string name) => files.ContainsKey(name);
    public Stream Open(string name) => files[name].OpenRead();
    public void Dispose() { }
}
