using Microsoft.AspNetCore.Http;

namespace Starbase.Plugin.Modules.EnhancedCollections;

internal static class TemplateImage
{
    internal const int MaxBytes = 16 * 1024 * 1024;

    internal static string? ContentType(string filename)
    {
        if (filename.Length < 36 || filename[32] != '.' || !Guid.TryParseExact(filename[..32], "N", out var id)
            || filename[..32] != id.ToString("N")) return null;
        return filename[33..] switch { "png" => "image/png", "jpg" => "image/jpeg", "webp" => "image/webp", _ => null };
    }

    internal static bool ValidPath(string? path) =>
        path is not null && path.StartsWith("images/", StringComparison.Ordinal) && ContentType(path[7..]) is not null;

    internal static bool MatchesFormat(IFormFile file)
    {
        if (file.Length is < 12 or > MaxBytes) return false;
        using var stream = file.OpenReadStream();
        Span<byte> header = stackalloc byte[12];
        stream.ReadExactly(header);
        return ContentType(file.FileName) switch
        {
            "image/png" => header.StartsWith(new byte[] {137,80,78,71,13,10,26,10}),
            "image/jpeg" => header.StartsWith(new byte[] {255,216,255}),
            "image/webp" => header[..4].SequenceEqual("RIFF"u8) && header[8..].SequenceEqual("WEBP"u8),
            _ => false
        };
    }
}
