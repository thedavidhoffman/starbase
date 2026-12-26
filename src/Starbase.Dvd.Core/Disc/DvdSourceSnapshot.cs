using System.Security.Cryptography;
using System.Text;

namespace Starbase.Dvd;

public sealed record DvdSourceStamp(long Bytes, DateTime ModifiedUtc, string? Fingerprint)
{
    public static DvdSourceStamp Read(string path, bool folder) => DvdSourceSnapshot.Capture(path, folder).Stamp;

    internal static DvdSourceStamp FromFiles(IReadOnlyDictionary<string, FileInfo> files)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long bytes = 0;
        DateTime modified = DateTime.MinValue;
        foreach (var (name, file) in files.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            bytes = checked(bytes + file.Length);
            if (file.LastWriteTimeUtc > modified) modified = file.LastWriteTimeUtc;
            hash.AppendData(Encoding.UTF8.GetBytes(FormattableString.Invariant($"{name}\0{file.Length}\0{file.LastWriteTimeUtc.Ticks}\n")));
        }
        return new(bytes, modified, Convert.ToHexString(hash.GetHashAndReset()));
    }
}

internal sealed class DvdSourceSnapshot
{
    private readonly DvdFolderFiles? folder;
    internal string Path { get; }
    internal DvdSourceStamp Stamp { get; }
    private DvdSourceSnapshot(string path, DvdFolderFiles? folder, DvdSourceStamp stamp)
        => (Path, this.folder, Stamp) = (path, folder, stamp);

    internal static DvdSourceSnapshot Capture(string path, bool isFolder)
    {
        if (isFolder)
        {
            var files = new DvdFolderFiles(path);
            return new(path, files, files.Stamp);
        }
        var file = new FileInfo(path);
        return new(path, null, new(file.Length, file.LastWriteTimeUtc, null));
    }

    internal IDvdFiles Open() => (IDvdFiles?)folder ?? new IsoDvdFiles(Path);
    internal void ValidateTitles(IEnumerable<TitleSet> sets) => folder?.ValidateTitles(sets);
}
