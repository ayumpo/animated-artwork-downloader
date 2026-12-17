using AnimatedArtworkDownloader.Models;

namespace AnimatedArtworkDownloader.Configuration;

public class SyncConfig
{
    public string LibraryPath { get; set; } = string.Empty;
    public int RescanIntervalMinutes { get; set; } = 24 * 60;

    public string ArtworkApiUrl { get; set; } = string.Empty;
    public int DelayBetweenApiRequestsMs { get; set; } = 2000;

    public ArtworkVariant ArtworkVariants { get; set; } = ArtworkVariant.Square;

    public string FfmpegBinaryPath { get; set; } = "ffmpeg";

    public int MinVariantResolution { get; set; } = 1000;
    public int WebpQuality { get; set; } = 50;

    /// <summary>
    /// Reject album matches whose edition (Deluxe, Live, Remastered, ...) or artist differs from the
    /// library album. Not needed when the files carry an Apple Music album id, which is matched exactly.
    /// </summary>
    public bool StrictAlbumMatch { get; set; } = true;

    /// <summary>Frame-rate cap for album covers (0 = keep the source frame rate).</summary>
    public int MaxFps { get; set; } = 0;

    /// <summary>libwebp compression effort 0-6 (higher = smaller file, slower encode).</summary>
    public int WebpCompressionLevel { get; set; } = 6;

    public string OutputFileName { get; set; } = "cover.webp";
    public string TallOutputFileName { get; set; } = "cover-tall.webp";

    /// <summary>Download Apple Music animated artist artwork as artist.webp.</summary>
    public bool ArtistArtworkEnabled { get; set; } = true;

    /// <summary>Apple Music storefront used for artist lookups.</summary>
    public string ArtistStorefront { get; set; } = "us";

    /// <summary>Artist WebP is cropped square and scaled down to at most this many pixels per side (0 = no limit).</summary>
    public int ArtistMaxSize { get; set; } = 720;

    /// <summary>Frame-rate cap for artist WebP (0 = keep source frame rate).</summary>
    public int ArtistMaxFps { get; set; } = 30;

    /// <summary>WebP quality for artist artwork. Defaults to WebpQuality when unset.</summary>
    public int? ArtistWebpQuality { get; set; }

    /// <summary>Days before an artist without animated artwork is checked again.</summary>
    public int ArtistNegativeCacheDays { get; set; } = 30;

    public string GetOutputFileName(ArtworkVariant variant) => variant switch
    {
        ArtworkVariant.Square => OutputFileName,
        ArtworkVariant.Tall => TallOutputFileName,
        _ => throw new ArgumentOutOfRangeException(nameof(variant), variant, "Only single artwork variants have an output file name.")
    };

    public static bool IsValidOutputFileName(string? fileName)
    {
        return !string.IsNullOrWhiteSpace(fileName)
               && fileName is not ("." or "..")
               && fileName == Path.GetFileName(fileName)
               && fileName.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
    }
}