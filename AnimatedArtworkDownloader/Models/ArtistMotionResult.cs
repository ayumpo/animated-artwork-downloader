namespace AnimatedArtworkDownloader.Models;

public enum ArtistMotionStatus
{
    Found,
    NotFound,
    RateLimited,
    Error
}

public record ArtistMotionResult(
    ArtistMotionStatus Status,
    string? PlaylistUrl = null,
    string? VideoKey = null,
    string? AppleArtistId = null,
    string? AppleArtistName = null,
    string? Reason = null)
{
    public static ArtistMotionResult NotFound(string reason, string? appleArtistId = null, string? appleArtistName = null)
        => new(ArtistMotionStatus.NotFound, AppleArtistId: appleArtistId, AppleArtistName: appleArtistName, Reason: reason);

    public static ArtistMotionResult RateLimited(string reason) => new(ArtistMotionStatus.RateLimited, Reason: reason);

    public static ArtistMotionResult Error(string reason) => new(ArtistMotionStatus.Error, Reason: reason);
}
