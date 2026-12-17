namespace AnimatedArtworkDownloader.Models;

/// <summary>An artist from the library and every folder that should receive artist.webp.</summary>
public record ArtistTarget(
    string ArtistName,
    IReadOnlyList<string> OutputDirectories,
    int AlbumCount
);
