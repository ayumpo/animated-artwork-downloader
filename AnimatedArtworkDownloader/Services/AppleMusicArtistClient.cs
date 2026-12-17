using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using AnimatedArtworkDownloader.Configuration;
using AnimatedArtworkDownloader.Models;

namespace AnimatedArtworkDownloader.Services;

/// <summary>
/// Looks up an artist's animated ("motion") artwork on Apple Music.
/// The artist id comes from the public iTunes Search API; the motion video comes from the
/// Apple Music catalog (editorialVideo), using the same web-player token approach as the
/// apple-music-animated-artworks API uses for albums.
/// </summary>
public partial class AppleMusicArtistClient(
    IHttpClientFactory httpClientFactory,
    IOptions<SyncConfig> config,
    ILogger<AppleMusicArtistClient> logger)
{
    public const string HttpClientName = "AppleMusic";
    private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";

    // Square first: it is what artist avatars use. Wide/fullscreen are centre-cropped as a fallback.
    private static readonly string[] PreferredVideoKeys =
    [
        "motionArtistSquare1x1",
        "motionSquareVideo1x1",
        "motionArtistFullscreen16x9",
        "motionArtistWide16x9"
    ];

    [GeneratedRegex(@"(/assets/[^""']+\.js)", RegexOptions.IgnoreCase)]
    private static partial Regex JsAssetRegex();

    [GeneratedRegex(@"[""'](eyJ[A-Za-z0-9\-_=]+\.[A-Za-z0-9\-_=]+\.[A-Za-z0-9\-_=]+)[""']")]
    private static partial Regex JwtRegex();

    private string? _token;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);

    public async Task<ArtistMotionResult> FindArtistMotionAsync(string artistName, CancellationToken ct)
    {
        try
        {
            var (searchStatus, artistId, appleName) = await SearchArtistIdAsync(artistName, ct);
            if (searchStatus == ArtistMotionStatus.RateLimited)
            {
                // The iTunes Search API has a low per-IP limit (album lookups use it too).
                // The Apple Music catalog search has separate limits, so try that instead.
                logger.LogInformation("iTunes search is rate limited, using the Apple Music catalog search for {Artist}.", artistName);
                (searchStatus, artistId, appleName) = await SearchArtistIdViaCatalogAsync(artistName, ct);
            }

            if (searchStatus != ArtistMotionStatus.Found)
            {
                return searchStatus switch
                {
                    ArtistMotionStatus.RateLimited => ArtistMotionResult.RateLimited("iTunes search rate limited"),
                    ArtistMotionStatus.NotFound => ArtistMotionResult.NotFound("No exact artist match in iTunes search"),
                    _ => ArtistMotionResult.Error("iTunes search failed")
                };
            }

            await DelayAsync(ct);
            return await GetArtistMotionByIdAsync(artistId!, appleName!, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Artist motion lookup failed for {Artist}", artistName);
            return ArtistMotionResult.Error(ex.Message);
        }
    }

    private async Task<(ArtistMotionStatus Status, string? Id, string? Name)> SearchArtistIdAsync(string artistName, CancellationToken ct)
    {
        var storefront = Storefront;
        var url = $"https://itunes.apple.com/search?term={Uri.EscapeDataString(artistName)}&entity=musicArtist&attribute=artistTerm&limit=25&country={storefront}";
        var client = httpClientFactory.CreateClient(HttpClientName);

        using var response = await client.GetAsync(url, ct);
        if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden)
        {
            return (ArtistMotionStatus.RateLimited, null, null);
        }

        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("iTunes search for {Artist} returned {Status}", artistName, (int)response.StatusCode);
            return (ArtistMotionStatus.Error, null, null);
        }

        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct));
        var match = PickArtistFromItunesResults(json, artistName);
        return match is null
            ? (ArtistMotionStatus.NotFound, null, null)
            : (ArtistMotionStatus.Found, match.Value.Id, match.Value.Name);
    }

    /// <summary>Returns the first search hit whose name matches exactly (after normalisation).</summary>
    public static (string Id, string Name)? PickArtistFromItunesResults(JsonNode? json, string artistName)
    {
        if (json?["results"] is not JsonArray results)
        {
            return null;
        }

        foreach (var result in results)
        {
            var name = result?["artistName"]?.GetValue<string>();
            var idNode = result?["artistId"];
            if (name is null || idNode is null)
            {
                continue;
            }

            if (ArtistNameMatcher.AreSame(name, artistName))
            {
                return (idNode.ToJsonString().Trim('"'), name);
            }
        }

        return null;
    }

    private async Task<ArtistMotionResult> GetArtistMotionByIdAsync(string artistId, string appleName, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            var token = await GetTokenAsync($"https://music.apple.com/{Storefront}/artist/{artistId}", forceRefresh: attempt > 1, ct);
            if (token is null)
            {
                return ArtistMotionResult.Error("Could not obtain Apple Music web token");
            }

            var apiUrl = $"https://amp-api.music.apple.com/v1/catalog/{Storefront}/artists/{artistId}?extend=editorialVideo&platform=web";
            using var request = new HttpRequestMessage(HttpMethod.Get, apiUrl);
            request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");
            request.Headers.TryAddWithoutValidation("Origin", "https://music.apple.com");
            request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);

            var client = httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.SendAsync(request, ct);

            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 1)
            {
                logger.LogInformation("Apple Music token rejected, refreshing it.");
                continue;
            }

            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden)
            {
                return ArtistMotionResult.RateLimited($"Apple Music catalog returned {(int)response.StatusCode}");
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return ArtistMotionResult.NotFound("Artist not in storefront catalog", artistId, appleName);
            }

            if (!response.IsSuccessStatusCode)
            {
                return ArtistMotionResult.Error($"Apple Music catalog returned {(int)response.StatusCode}");
            }

            var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct));
            return ParseArtistResponse(json, artistId, appleName);
        }

        return ArtistMotionResult.Error("Apple Music token rejected twice");
    }

    private async Task<(ArtistMotionStatus Status, string? Id, string? Name)> SearchArtistIdViaCatalogAsync(string artistName, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            var token = await GetTokenAsync($"https://music.apple.com/{Storefront}/browse", forceRefresh: attempt > 1, ct);
            if (token is null)
            {
                return (ArtistMotionStatus.Error, null, null);
            }

            var url = $"https://amp-api.music.apple.com/v1/catalog/{Storefront}/search?term={Uri.EscapeDataString(artistName)}&types=artists&limit=25&platform=web";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");
            request.Headers.TryAddWithoutValidation("Origin", "https://music.apple.com");
            request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);

            var client = httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.SendAsync(request, ct);

            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 1)
            {
                continue;
            }

            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden)
            {
                return (ArtistMotionStatus.RateLimited, null, null);
            }

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Apple Music catalog search for {Artist} returned {Status}", artistName, (int)response.StatusCode);
                return (ArtistMotionStatus.Error, null, null);
            }

            var match = PickArtistFromCatalogSearch(JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)), artistName);
            return match is null
                ? (ArtistMotionStatus.NotFound, null, null)
                : (ArtistMotionStatus.Found, match.Value.Id, match.Value.Name);
        }

        return (ArtistMotionStatus.Error, null, null);
    }

    /// <summary>Returns the first catalog search hit whose name matches exactly (after normalisation).</summary>
    public static (string Id, string Name)? PickArtistFromCatalogSearch(JsonNode? json, string artistName)
    {
        if (json?["results"]?["artists"]?["data"] is not JsonArray artists)
        {
            return null;
        }

        foreach (var artist in artists)
        {
            var id = artist?["id"]?.GetValue<string>();
            var name = artist?["attributes"]?["name"]?.GetValue<string>();
            if (id != null && name != null && ArtistNameMatcher.AreSame(name, artistName))
            {
                return (id, name);
            }
        }

        return null;
    }

    /// <summary>Picks the best motion video from an Apple Music catalog artist response.</summary>
    public static ArtistMotionResult ParseArtistResponse(JsonNode? json, string artistId, string appleName)
    {
        var attributes = json?["data"]?[0]?["attributes"];
        if (attributes is null)
        {
            return ArtistMotionResult.Error("Unexpected Apple Music response (no data[0].attributes)");
        }

        var name = attributes["name"]?.GetValue<string>() ?? appleName;
        if (attributes["editorialVideo"] is not JsonObject videos || videos.Count == 0)
        {
            return ArtistMotionResult.NotFound("Artist has no motion artwork", artistId, name);
        }

        var available = videos
            .Select(kv => (Key: kv.Key, Url: kv.Value?["video"]?.GetValue<string>()))
            .Where(v => !string.IsNullOrWhiteSpace(v.Url))
            .ToList();

        if (available.Count == 0)
        {
            return ArtistMotionResult.NotFound("editorialVideo present but has no video URLs", artistId, name);
        }

        var chosen = PreferredVideoKeys
            .Select(key => available.FirstOrDefault(v => string.Equals(v.Key, key, StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault(v => v.Url != null);

        if (chosen.Url is null)
        {
            // Unknown key names: prefer anything square, otherwise take the first one (it is cropped square later).
            chosen = available.FirstOrDefault(v => v.Key.Contains("square", StringComparison.OrdinalIgnoreCase) || v.Key.Contains("1x1"));
            if (chosen.Url is null) chosen = available[0];
        }

        return new ArtistMotionResult(ArtistMotionStatus.Found, chosen.Url, chosen.Key, artistId, name);
    }

    private async Task<string?> GetTokenAsync(string pageUrl, bool forceRefresh, CancellationToken ct)
    {
        await _tokenLock.WaitAsync(ct);
        try
        {
            if (_token != null && !forceRefresh)
            {
                return _token;
            }

            _token = null;
            var client = httpClientFactory.CreateClient(HttpClientName);

            using var pageRequest = new HttpRequestMessage(HttpMethod.Get, pageUrl);
            pageRequest.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            using var pageResponse = await client.SendAsync(pageRequest, ct);
            if (!pageResponse.IsSuccessStatusCode)
            {
                logger.LogWarning("Apple Music page {Url} returned {Status} while fetching token", pageUrl, (int)pageResponse.StatusCode);
                return null;
            }

            var html = await pageResponse.Content.ReadAsStringAsync(ct);
            var scripts = JsAssetRegex().Matches(html).Select(m => m.Groups[1].Value).Distinct()
                .OrderByDescending(p => p.Contains("index") || p.Contains("web-client") || p.Contains("apple-music"))
                .ToList();

            foreach (var script in scripts)
            {
                using var jsRequest = new HttpRequestMessage(HttpMethod.Get, $"https://music.apple.com{script}");
                jsRequest.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
                using var jsResponse = await client.SendAsync(jsRequest, ct);
                if (!jsResponse.IsSuccessStatusCode) continue;

                var match = JwtRegex().Match(await jsResponse.Content.ReadAsStringAsync(ct));
                if (match.Success)
                {
                    _token = match.Groups[1].Value;
                    logger.LogInformation("Obtained Apple Music web token.");
                    return _token;
                }
            }

            logger.LogWarning("No Apple Music web token found in {Count} scripts.", scripts.Count);
            return null;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private string Storefront => string.IsNullOrWhiteSpace(config.Value.ArtistStorefront) ? "us" : config.Value.ArtistStorefront.Trim().ToLowerInvariant();

    private Task DelayAsync(CancellationToken ct)
    {
        var delay = Math.Max(0, config.Value.DelayBetweenApiRequestsMs);
        return delay == 0 ? Task.CompletedTask : Task.Delay(delay, ct);
    }
}
