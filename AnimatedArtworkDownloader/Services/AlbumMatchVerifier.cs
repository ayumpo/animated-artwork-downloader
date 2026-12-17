namespace AnimatedArtworkDownloader.Services;

/// <summary>
/// Double-checks the album the artwork API matched by name. The API treats an edition
/// ("Slippery When Wet (Deluxe Edition)") and the plain album ("Slippery When Wet") as the same
/// album, but they are separate Apple Music releases and often only one has animated artwork.
/// </summary>
public static class AlbumMatchVerifier
{
    // Words that make a release a different edition. Several spellings map to one key.
    private static readonly Dictionary<string, string> EditionWords = new(StringComparer.Ordinal)
    {
        ["deluxe"] = "deluxe",
        ["expanded"] = "expanded",
        ["remaster"] = "remaster", ["remastered"] = "remaster", ["remasterizado"] = "remaster",
        ["remasterizada"] = "remaster", ["remasterise"] = "remaster", ["remasterised"] = "remaster",
        ["anniversary"] = "anniversary", ["aniversario"] = "anniversary",
        ["live"] = "live", ["vivo"] = "live",
        ["acoustic"] = "acoustic", ["acustico"] = "acoustic",
        ["instrumental"] = "instrumental", ["instrumentals"] = "instrumental", ["instrumentales"] = "instrumental",
        ["bonus"] = "bonus",
        ["special"] = "special", ["especial"] = "special",
        ["collector"] = "collector", ["collectors"] = "collector",
        ["platinum"] = "platinum",
        ["complete"] = "complete",
        ["legacy"] = "legacy",
        ["extended"] = "extended",
        ["reissue"] = "reissue",
        ["mono"] = "mono",
        ["demo"] = "demo", ["demos"] = "demo",
        ["karaoke"] = "karaoke",
        ["playback"] = "playback", ["pistas"] = "playback",
        ["sped"] = "sped", ["slowed"] = "slowed",
        ["commentary"] = "commentary",
        ["international"] = "international"
    };

    /// <summary>True when both names describe the same edition (same edition words, in any wording).</summary>
    public static bool IsSameEdition(string requestedAlbum, string matchedAlbum)
        => EditionKeys(requestedAlbum).SetEquals(EditionKeys(matchedAlbum));

    public static IReadOnlySet<string> EditionKeys(string albumName)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var word in ArtistNameMatcher.Normalize(albumName).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (EditionWords.TryGetValue(word, out var key))
            {
                keys.Add(key);
            }
        }
        return keys;
    }

    /// <summary>
    /// True when the matched artist is plausibly the requested one: same name (small typos allowed),
    /// or one name contains the other as whole words ("Elevation Worship" / "Elevation Worship &amp; Maverick City Music").
    /// </summary>
    public static bool IsSameArtist(string requestedArtist, string matchedArtist)
    {
        if (ArtistNameMatcher.AreSimilar(requestedArtist, matchedArtist))
        {
            return true;
        }

        var a = " " + ArtistNameMatcher.Normalize(requestedArtist) + " ";
        var b = " " + ArtistNameMatcher.Normalize(matchedArtist) + " ";
        return a.Trim().Length > 0 && b.Trim().Length > 0 && (a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal));
    }

    /// <summary>Null when the match is acceptable, otherwise the reason it is rejected.</summary>
    public static string? RejectReason(string requestedArtist, string requestedAlbum, string? matchedArtist, string? matchedAlbum)
    {
        if (!string.IsNullOrWhiteSpace(matchedAlbum) && !IsSameEdition(requestedAlbum, matchedAlbum))
        {
            return $"Apple match \"{matchedAlbum}\" is a different edition than \"{requestedAlbum}\"";
        }

        if (!string.IsNullOrWhiteSpace(matchedArtist) && !IsSameArtist(requestedArtist, matchedArtist))
        {
            return $"Apple match is by \"{matchedArtist}\", not \"{requestedArtist}\"";
        }

        return null;
    }
}
