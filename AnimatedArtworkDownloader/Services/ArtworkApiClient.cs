using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using AnimatedArtworkDownloader.Configuration;
using AnimatedArtworkDownloader.Models;
using System.Text.Json;

namespace AnimatedArtworkDownloader.Services;

public class ArtworkApiClient(
    IHttpClientFactory httpClientFactory,
    IOptions<SyncConfig> config,
    ILogger<ArtworkApiClient> logger)
{
    private const string ClientName = "ArtworkApi";
    private static readonly TimeSpan StartupProbeInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan StartupProbeTimeout = TimeSpan.FromSeconds(3);

    private static readonly IReadOnlyDictionary<ArtworkVariant, string> PlaylistUrlPropertyNames = new Dictionary<ArtworkVariant, string>
    {
        [ArtworkVariant.Square] = "url",
        [ArtworkVariant.Tall] = "url_tall"
    };

    public async Task WaitUntilApiIsReachableAsync(CancellationToken cancellationToken)
    {
        var baseUrl = config.Value.ArtworkApiUrl.Trim();

        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            throw new InvalidOperationException("ArtworkApiUrl is not configured.");
        }

        var client = httpClientFactory.CreateClient(ClientName);
        var attempts = 0;

        while (true)
        {
            attempts++;
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(StartupProbeTimeout);

                using var response = await client.GetAsync(baseUrl, timeoutCts.Token);
                logger.LogInformation("Artwork API is reachable at {BaseUrl} (status {StatusCode}) after {Attempts} attempt{Plural}.", baseUrl, (int)response.StatusCode, attempts, attempts == 1 ? string.Empty : "s");
                return;
            }
            catch (HttpRequestException ex)
            {
                logger.LogInformation("Waiting for Artwork API at {BaseUrl} (attempt {Attempt}): {Reason}", baseUrl, attempts, ex.Message);
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogInformation("Waiting for Artwork API at {BaseUrl} (attempt {Attempt} timed out after {TimeoutSeconds}s)...", baseUrl, attempts, (int)StartupProbeTimeout.TotalSeconds);
            }

            await Task.Delay(StartupProbeInterval, cancellationToken);
        }
    }

    public async Task<ArtworkSearchResult> SearchAnimatedCoverAsync(AlbumDirectory album, CancellationToken cancellationToken)
    {
        var baseUrl = config.Value.ArtworkApiUrl.Trim();

        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return ArtworkSearchResult.NotFound("ArtworkApiUrl not configured");
        }

        // An Apple Music album id in the tags identifies the exact release: look it up directly.
        var byId = !string.IsNullOrWhiteSpace(album.AppleMusicAlbumId);
        var endpoint = byId
            ? BuildUrlEndpoint(baseUrl, $"https://music.apple.com/us/album/{album.AppleMusicAlbumId}")
            : BuildSearchEndpoint(baseUrl, album.ArtistName, album.AlbumName);
        var client = httpClientFactory.CreateClient(ClientName);

        using var response = await client.GetAsync(endpoint, cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return ArtworkSearchResult.NotFound(byId ? $"no animated artwork for Apple Music album {album.AppleMusicAlbumId}" : "API returned 404");
        }

        if (!response.IsSuccessStatusCode)
        {
            var reason = $"API returned {(int)response.StatusCode} ({response.ReasonPhrase})";
            logger.LogWarning("Artwork search failed for {Artist} - {Album}: {Reason}", album.ArtistName, album.AlbumName, reason);
            return ArtworkSearchResult.NotFound(reason);
        }

        var payload = await response.Content.ReadAsStringAsync(cancellationToken);
        
        using var doc = JsonDocument.Parse(payload);

        if (!byId && config.Value.StrictAlbumMatch)
        {
            var matchedArtist = GetString(doc.RootElement, "artist");
            var matchedAlbum = GetString(doc.RootElement, "album");
            var rejectReason = AlbumMatchVerifier.RejectReason(album.ArtistName, album.AlbumName, matchedArtist, matchedAlbum);
            if (rejectReason != null)
            {
                logger.LogInformation("Rejected match for {Artist} - {Album}: {Reason}", album.ArtistName, album.AlbumName, rejectReason);
                return ArtworkSearchResult.NotFound(rejectReason);
            }
        }

        var playlistUrls = new Dictionary<ArtworkVariant, string>();

        foreach (var (variant, propertyName) in PlaylistUrlPropertyNames)
        {
            if (doc.RootElement.TryGetProperty(propertyName, out var playlistUrlElement)
                && playlistUrlElement.ValueKind == JsonValueKind.String
                && playlistUrlElement.GetString() is { } playlistUrl
                && !string.IsNullOrWhiteSpace(playlistUrl))
            {
                playlistUrls[variant] = playlistUrl;
            }
        }

        if (playlistUrls.Count == 0)
        {
            return ArtworkSearchResult.NotFound("No m3u8 URL in API response");
        }

        return ArtworkSearchResult.Found(playlistUrls);
    }

    private static string? GetString(JsonElement root, string propertyName)
        => root.TryGetProperty(propertyName, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;

    private static string BuildUrlEndpoint(string baseUrl, string appleMusicUrl)
    {
        var normalizedBase = baseUrl.EndsWith('/') ? baseUrl[..^1] : baseUrl;
        return $"{normalizedBase}/api/v1/artwork/url?url={Uri.EscapeDataString(appleMusicUrl)}";
    }

    private static string BuildSearchEndpoint(string baseUrl, string artist, string album)
    {
        var normalizedBase = baseUrl.EndsWith('/') ? baseUrl[..^1] : baseUrl;

        var builder = new StringBuilder();
        builder.Append(normalizedBase);
        builder.Append("/api/v1/artwork/search?artist=");
        builder.Append(Uri.EscapeDataString(artist));
        builder.Append("&album=");
        builder.Append(Uri.EscapeDataString(album));
        return builder.ToString();
    }
}