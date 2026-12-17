using Microsoft.Extensions.Options;
using AnimatedArtworkDownloader.Configuration;
using AnimatedArtworkDownloader.Models;

namespace AnimatedArtworkDownloader.Services;

public class ArtistSyncOrchestrator(
    ArtistScanner scanner,
    AppleMusicArtistClient appleMusic,
    IAnimatedCoverConverter converter,
    FileNegativeArtistCache negativeCache,
    IOptions<SyncConfig> config,
    ILogger<ArtistSyncOrchestrator> logger)
{
    public const string ArtistFileName = "artist.webp";
    private const int MaxConsecutiveErrors = 5;

    // After an Apple rate limit, wait this long before retrying the same artist; give up after the last one.
    private static readonly TimeSpan[] RateLimitBackoff = [TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(30)];

    public async Task RunAsync(CancellationToken ct)
    {
        var targets = scanner.ScanLibrary(ct);
        var pending = targets.Where(t => t.OutputDirectories.Any(d => !File.Exists(Path.Combine(d, ArtistFileName)))).ToList();
        logger.LogInformation("{Pending} of {Total} artists are missing an animated artist.webp.", pending.Count, targets.Count);

        int created = 0, copied = 0, skippedCached = 0, notFound = 0, consecutiveErrors = 0, index = 0;

        foreach (var artist in pending)
        {
            ct.ThrowIfCancellationRequested();
            index++;

            // Already have it somewhere (e.g. a new album folder appeared): just copy, no lookup.
            var existing = artist.OutputDirectories.Select(d => Path.Combine(d, ArtistFileName)).FirstOrDefault(File.Exists);
            if (existing != null)
            {
                copied += CopyToMissing(existing, artist);
                continue;
            }

            if (negativeCache.IsCachedAsMissing(artist.ArtistName))
            {
                skippedCached++;
                continue;
            }

            logger.LogInformation("[{Current}/{Total}] Looking up animated artist artwork for {Artist}", index, pending.Count, artist.ArtistName);
            var result = await appleMusic.FindArtistMotionAsync(artist.ArtistName, ct);

            for (var retry = 0; result.Status == ArtistMotionStatus.RateLimited && retry < RateLimitBackoff.Length; retry++)
            {
                logger.LogWarning("Apple rate limit hit ({Reason}). Waiting {Minutes} minutes before retrying {Artist}.",
                    result.Reason, RateLimitBackoff[retry].TotalMinutes, artist.ArtistName);
                await Task.Delay(RateLimitBackoff[retry], ct);
                result = await appleMusic.FindArtistMotionAsync(artist.ArtistName, ct);
            }

            switch (result.Status)
            {
                case ArtistMotionStatus.RateLimited:
                    logger.LogWarning("Apple is still rate limiting ({Reason}). Stopping the artist pass until the next scan.", result.Reason);
                    LogSummary(created, copied, notFound, skippedCached);
                    return;

                case ArtistMotionStatus.Error:
                    consecutiveErrors++;
                    logger.LogWarning("Artist lookup failed for {Artist}: {Reason}", artist.ArtistName, result.Reason);
                    if (consecutiveErrors >= MaxConsecutiveErrors)
                    {
                        logger.LogWarning("{Count} artist lookups failed in a row. Stopping the artist pass until the next scan.", consecutiveErrors);
                        LogSummary(created, copied, notFound, skippedCached);
                        return;
                    }
                    await DelayAsync(ct);
                    continue;

                case ArtistMotionStatus.NotFound:
                    consecutiveErrors = 0;
                    notFound++;
                    negativeCache.StoreMissing(artist.ArtistName, result.Reason ?? "Not found", result.AppleArtistId);
                    logger.LogInformation("No animated artwork for {Artist} ({Reason}{Id}).", artist.ArtistName, result.Reason,
                        result.AppleArtistId is null ? "" : $", Apple id {result.AppleArtistId}");
                    await DelayAsync(ct);
                    continue;
            }

            consecutiveErrors = 0;
            logger.LogInformation("Found {Key} for {Artist} (Apple: {AppleName}, id {Id}).", result.VideoKey, artist.ArtistName, result.AppleArtistName, result.AppleArtistId);

            var firstOutput = Path.Combine(artist.OutputDirectories[0], ArtistFileName);
            try
            {
                await converter.ConvertHlsToWebpAsync(result.PlaylistUrl!, firstOutput, BuildConversionOptions(), ct);
                negativeCache.Remove(artist.ArtistName);
                created++;
                logger.LogInformation("Animated artist artwork created at {Path} ({SizeMb:0.0} MB)", firstOutput, new FileInfo(firstOutput).Length / 1_000_000d);
                copied += CopyToMissing(firstOutput, artist);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to convert artist artwork for {Artist}", artist.ArtistName);
            }

            await DelayAsync(ct);
        }

        LogSummary(created, copied, notFound, skippedCached);
    }

    public WebpConversionOptions BuildConversionOptions()
    {
        var c = config.Value;
        var filters = new List<string> { "crop='min(iw,ih)':'min(iw,ih)'" };
        if (c.ArtistMaxSize > 0)
        {
            filters.Add($"scale='min(iw,{c.ArtistMaxSize})':-2:flags=lanczos");
        }
        if (c.ArtistMaxFps > 0)
        {
            filters.Add($"fps={c.ArtistMaxFps}");
        }

        var minVariant = c.ArtistMaxSize > 0 ? c.ArtistMaxSize : c.MinVariantResolution;
        return new WebpConversionOptions(minVariant, c.ArtistWebpQuality ?? c.WebpQuality, string.Join(',', filters));
    }

    private int CopyToMissing(string source, ArtistTarget artist)
    {
        var count = 0;
        foreach (var dir in artist.OutputDirectories)
        {
            var destination = Path.Combine(dir, ArtistFileName);
            if (File.Exists(destination)) continue;

            try
            {
                var tmp = Path.Combine(dir, $".artist.{Guid.NewGuid():N}.tmp.webp");
                File.Copy(source, tmp);
                File.Move(tmp, destination);
                count++;
                logger.LogInformation("Copied artist artwork for {Artist} to {Path}", artist.ArtistName, destination);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Could not copy artist artwork to {Path}: {Reason}", destination, ex.Message);
            }
        }
        return count;
    }

    private void LogSummary(int created, int copied, int notFound, int skippedCached)
        => logger.LogInformation(
            "Artist processing completed. Created {Created}, copied {Copied}, no artwork {NotFound}, skipped (cached as none) {Cached}.",
            created, copied, notFound, skippedCached);

    private Task DelayAsync(CancellationToken ct)
    {
        var delay = Math.Max(0, config.Value.DelayBetweenApiRequestsMs);
        return delay == 0 ? Task.CompletedTask : Task.Delay(delay, ct);
    }
}
