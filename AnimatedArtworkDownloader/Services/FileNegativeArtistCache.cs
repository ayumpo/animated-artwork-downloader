using System.Text.Json;
using Microsoft.Extensions.Options;
using AnimatedArtworkDownloader.Configuration;

namespace AnimatedArtworkDownloader.Services;

public record NegativeArtistCacheEntry(string ArtistName, string Reason, DateTimeOffset LastCheckedUtc, string? AppleArtistId = null);

/// <summary>Remembers artists without animated artwork so they are not looked up on every scan. Entries expire.</summary>
public class FileNegativeArtistCache(IOptions<SyncConfig> config, ILogger<FileNegativeArtistCache> logger)
{
    private const string FileName = "artist-negative-cache.json";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly object _sync = new();
    private Dictionary<string, NegativeArtistCacheEntry>? _entries;

    public bool IsCachedAsMissing(string artistName)
    {
        lock (_sync)
        {
            EnsureLoaded();
            if (!_entries!.TryGetValue(ArtistNameMatcher.Normalize(artistName), out var entry))
            {
                return false;
            }

            var maxAge = TimeSpan.FromDays(Math.Max(0, config.Value.ArtistNegativeCacheDays));
            return DateTimeOffset.UtcNow - entry.LastCheckedUtc < maxAge;
        }
    }

    public void StoreMissing(string artistName, string reason, string? appleArtistId)
    {
        lock (_sync)
        {
            EnsureLoaded();
            _entries![ArtistNameMatcher.Normalize(artistName)] = new NegativeArtistCacheEntry(artistName, reason, DateTimeOffset.UtcNow, appleArtistId);
            Persist();
        }
    }

    public void Remove(string artistName)
    {
        lock (_sync)
        {
            EnsureLoaded();
            if (_entries!.Remove(ArtistNameMatcher.Normalize(artistName)))
            {
                Persist();
            }
        }
    }

    private void EnsureLoaded()
    {
        if (_entries != null) return;

        _entries = new Dictionary<string, NegativeArtistCacheEntry>(StringComparer.Ordinal);
        var path = GetPath();
        if (!File.Exists(path)) return;

        try
        {
            var list = JsonSerializer.Deserialize<List<NegativeArtistCacheEntry>>(File.ReadAllText(path)) ?? [];
            foreach (var entry in list)
            {
                _entries[ArtistNameMatcher.Normalize(entry.ArtistName)] = entry;
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to load artist negative cache. Starting empty.");
        }
    }

    private void Persist()
    {
        var path = GetPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var payload = _entries!.Values.OrderBy(e => e.ArtistName, StringComparer.OrdinalIgnoreCase).ToList();
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(payload, JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }

    private string GetPath()
    {
        var basePath = string.IsNullOrWhiteSpace(config.Value.LibraryPath) ? AppContext.BaseDirectory : config.Value.LibraryPath;
        return Path.Combine(basePath, ".animatedartworkdownloader", FileName);
    }
}
