using Microsoft.Extensions.Options;
using AnimatedArtworkDownloader.Configuration;
using AnimatedArtworkDownloader.Models;

namespace AnimatedArtworkDownloader.Services;

/// <summary>
/// Finds artists in the library and decides where their artist.webp should be written.
///
/// Navidrome (0.55+) looks for "artist.*" in the common parent of all of an artist's album folders,
/// then for "artist.*" inside the album folders themselves ("album/artist.*"). When an artist's albums
/// are split over several artist folders (e.g. music/X and music/octo-fiesta-downloads/X) the common
/// parent is the library root, so a copy is also placed in one album folder.
/// </summary>
public class ArtistScanner(IOptions<SyncConfig> config, ILogger<ArtistScanner> logger)
{
    private static readonly string[] SupportedExtensions = [".mp3", ".flac", ".m4a", ".ogg", ".opus", ".wma", ".aac", ".wav", ".alac", ".aiff"];
    private const int MaxArtistFolderLevels = 3;

    public IReadOnlyList<ArtistTarget> ScanLibrary(CancellationToken ct = default)
    {
        var basePath = config.Value.LibraryPath;
        var albums = ScanAlbumFolders(ct);
        var targets = BuildTargets(basePath, albums, logger);
        logger.LogInformation("Artist scan finished: {Albums} album folders, {Artists} artists with a folder.", albums.Count, targets.Count);
        return targets;
    }

    /// <summary>Every folder holding audio, with the album artist read from its first audio file.</summary>
    public IReadOnlyList<(string AlbumDir, string Artist)> ScanAlbumFolders(CancellationToken ct = default)
    {
        var basePath = config.Value.LibraryPath;
        if (string.IsNullOrWhiteSpace(basePath) || !Directory.Exists(basePath))
        {
            logger.LogError("Library path '{Path}' does not exist or is not configured.", basePath);
            return [];
        }

        logger.LogInformation("Scanning library at '{Path}' for artists...", basePath);
        var albums = new List<(string AlbumDir, string Artist)>();
        var dirCount = 0;

        foreach (var dir in EnumerateDirectories(basePath))
        {
            ct.ThrowIfCancellationRequested();
            dirCount++;

            string? firstAudioFile;
            try
            {
                firstAudioFile = Directory.EnumerateFiles(dir)
                    .Where(f => !Path.GetFileName(f).StartsWith('.'))
                    .FirstOrDefault(f => SupportedExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Skipping dir '{Dir}': {Reason}", dir, ex.Message);
                continue;
            }

            if (firstAudioFile == null)
            {
                continue;
            }

            try
            {
                using var file = TagLib.File.Create(firstAudioFile);
                var artist = file.Tag.FirstAlbumArtist ?? file.Tag.FirstPerformer;
                if (!string.IsNullOrWhiteSpace(artist))
                {
                    albums.Add((dir, artist.Trim()));
                }
            }
            catch (Exception ex)
            {
                logger.LogDebug("Failed to read tags from '{File}': {Reason}", firstAudioFile, ex.Message);
            }
        }

        logger.LogDebug("Scanned {Dirs} directories.", dirCount);
        return albums;
    }

    /// <summary>Pure grouping logic, separated from file IO so it can be tested.</summary>
    public static IReadOnlyList<ArtistTarget> BuildTargets(string libraryRoot, IEnumerable<(string AlbumDir, string Artist)> albums, ILogger? logger = null)
    {
        var root = Path.GetFullPath(libraryRoot).TrimEnd(Path.DirectorySeparatorChar);
        var targets = new List<ArtistTarget>();

        var groups = albums
            .Where(a => !ArtistNameMatcher.IsCompilationArtist(a.Artist) && ArtistNameMatcher.Normalize(a.Artist).Length > 0)
            .Select(a => (AlbumDir: Path.GetFullPath(a.AlbumDir).TrimEnd(Path.DirectorySeparatorChar), a.Artist))
            .GroupBy(a => ArtistNameMatcher.Normalize(a.Artist));

        foreach (var group in groups)
        {
            // Display name: the most common spelling in the tags.
            var artistName = group.GroupBy(a => a.Artist).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).First().Key;
            var albumDirs = group.Select(a => a.AlbumDir).Distinct().OrderBy(d => d, StringComparer.Ordinal).ToList();

            var artistFolders = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var albumDir in albumDirs)
            {
                var folder = FindArtistFolder(root, albumDir, artistName, ArtistNameMatcher.AreSame)
                             ?? FindArtistFolder(root, albumDir, artistName, ArtistNameMatcher.AreSimilar);
                if (folder != null) artistFolders.Add(folder);
            }

            if (artistFolders.Count == 0)
            {
                logger?.LogDebug("Skipping artist {Artist}: no folder named after the artist.", artistName);
                continue;
            }

            var outputs = new List<string>(artistFolders);

            if (!IsCoveredByNavidromeArtistFolder(root, albumDirs, artistFolders))
            {
                // Navidrome won't find artist.* in the artist folder: add one album folder ("album/artist.*").
                var fallbackAlbum = albumDirs.FirstOrDefault(d => artistFolders.Any(f => IsSameOrUnder(d, f))) ?? albumDirs[0];
                if (!outputs.Contains(fallbackAlbum, StringComparer.Ordinal))
                {
                    outputs.Add(fallbackAlbum);
                }
            }

            targets.Add(new ArtistTarget(artistName, outputs, albumDirs.Count));
        }

        return targets.OrderBy(t => t.ArtistName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Walks up from the album folder (itself included) looking for a folder named after the artist.
    /// The match closest to the library root wins, so an album titled after the artist
    /// (music/CeCe Winans/CeCe Winans) resolves to the artist folder, not the album.
    /// </summary>
    private static string? FindArtistFolder(string root, string albumDir, string artistName, Func<string?, string?, bool> matches)
    {
        string? found = null;
        var current = albumDir;
        for (var level = 0; level <= MaxArtistFolderLevels && current != null; level++)
        {
            if (string.Equals(current, root, StringComparison.Ordinal) || !IsSameOrUnder(current, root))
            {
                break;
            }

            if (matches(Path.GetFileName(current), artistName))
            {
                found = current;
            }

            current = Path.GetDirectoryName(current);
        }

        return found;
    }

    /// <summary>Mirrors Navidrome's artist-folder calculation (core/artwork/folders_artist.go, 0.64).</summary>
    private static bool IsCoveredByNavidromeArtistFolder(string root, IReadOnlyList<string> albumDirs, ISet<string> artistFolders)
    {
        var navidromeFolder = albumDirs.Count >= 2 ? CommonDirectory(albumDirs) : Path.GetDirectoryName(albumDirs[0]);
        var current = navidromeFolder;

        for (var level = 0; level < 3 && current != null && IsSameOrUnder(current, root); level++)
        {
            if (artistFolders.Contains(current))
            {
                return true;
            }

            if (string.Equals(current, root, StringComparison.Ordinal)) break;
            current = Path.GetDirectoryName(current);
        }

        return false;
    }

    private static string CommonDirectory(IReadOnlyList<string> paths)
    {
        var split = paths.Select(p => p.Split(Path.DirectorySeparatorChar)).ToList();
        var common = new List<string>();
        for (var i = 0; ; i++)
        {
            if (split.Any(s => s.Length <= i)) break;
            var part = split[0][i];
            if (split.Any(s => !string.Equals(s[i], part, StringComparison.Ordinal))) break;
            common.Add(part);
        }

        var joined = string.Join(Path.DirectorySeparatorChar, common);
        return joined.Length == 0 ? Path.DirectorySeparatorChar.ToString() : joined;
    }

    private static bool IsSameOrUnder(string path, string parent)
        => string.Equals(path, parent, StringComparison.Ordinal)
           || path.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private IEnumerable<string> EnumerateDirectories(string basePath)
    {
        var stack = new Stack<string>();
        stack.Push(basePath);

        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            yield return dir;

            string[] children;
            try
            {
                children = Directory.GetDirectories(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Cannot list '{Dir}': {Reason}", dir, ex.Message);
                continue;
            }

            foreach (var child in children.OrderByDescending(c => c, StringComparer.Ordinal))
            {
                var name = Path.GetFileName(child);
                // Skip hidden/system folders (.quarantine, @eaDir, #recycle, the downloader's own cache).
                if (name.StartsWith('.') || name.StartsWith('@') || name.StartsWith('#'))
                {
                    continue;
                }

                stack.Push(child);
            }
        }
    }
}
