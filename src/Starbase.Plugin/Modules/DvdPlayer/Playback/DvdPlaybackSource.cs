using Starbase.Plugin.Modules.DvdPlayer.Library;
namespace Starbase.Plugin.Modules.DvdPlayer.Playback;

/// <summary>DVD reader selection supplied by capability discovery.</summary>
public sealed class DvdPlaybackSettings
{
    private string _ffmpegPath = string.Empty;
    internal string HelperPath { get; init; } = Configuration.DvdNativeHost.ExecutablePath;
    internal Func<string>? FfmpegProvider { get; init; }
    public string FfmpegPath { get => FfmpegProvider?.Invoke() ?? _ffmpegPath; init => _ffmpegPath = value; }
}

public sealed class PlaybackException(int statusCode, string code, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
}

public sealed class DvdPlaybackSource(DvdPlaybackSettings settings)
{
    internal string HelperPath => settings.HelperPath;

    public bool IsAvailable(DvdDisc? disc) => IsAvailable(disc, null);

    internal bool IsAvailable(DvdDisc? disc, Lazy<DvdSourceStamp>? observation)
    {
        if (disc is null) return false;
        try { RequireAvailable(disc, observation); return true; }
        catch (Exception e) when (e is PlaybackException or IOException or UnauthorizedAccessException) { return false; }
    }

    public (string IsoPath, string FfmpegPath) RequireAvailable(DvdDisc definition) => RequireAvailable(definition, null);

    private (string IsoPath, string FfmpegPath) RequireAvailable(DvdDisc definition, Lazy<DvdSourceStamp>? observation)
    {
        string isoPath = definition.SourcePath, ffmpegPath = settings.FfmpegPath;
        if (!definition.SourceCurrent) throw new PlaybackException(409, "source-changed", "Scan this DVD again before playback.");
        if (!File.Exists(ffmpegPath)) throw new PlaybackException(503, "source-unavailable", "Bundled FFmpeg is unavailable.");
        DvdSourceStamp stamp;
        try { stamp = observation?.Value ?? definition.ReadSourceStamp(); }
        catch (InvalidDataException e) { throw new PlaybackException(409, "source-changed", e.Message); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { throw new PlaybackException(503, "source-unavailable", "The scanned DVD source is unavailable."); }
        var expected = definition.Manifest.GetProperty("disc").GetProperty("sourceBytes").GetInt64();
        if (stamp.Bytes != expected || stamp.ModifiedUtc != definition.SourceModifiedUtc || stamp.Fingerprint != definition.SourceFingerprint)
            throw new PlaybackException(409, "source-changed", "The DVD changed since scanning. Scan it again before playback.");
        return (isoPath, ffmpegPath);
    }

}
