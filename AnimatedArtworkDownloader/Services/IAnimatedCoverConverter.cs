namespace AnimatedArtworkDownloader.Services;

/// <param name="MinVariantResolution">Pick the smallest HLS variant at least this wide and tall (0 = largest).</param>
/// <param name="Quality">libwebp quality 0-100.</param>
/// <param name="VideoFilter">ffmpeg -vf filter chain (no double quotes).</param>
public record WebpConversionOptions(int MinVariantResolution, int Quality, string VideoFilter);

public interface IAnimatedCoverConverter
{
    Task ConvertHlsToWebpAsync(string playlistUrl, string outputFilePath, CancellationToken cancellationToken);

    Task ConvertHlsToWebpAsync(string playlistUrl, string outputFilePath, WebpConversionOptions options, CancellationToken cancellationToken);
}
