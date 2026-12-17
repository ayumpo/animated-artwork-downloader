using System.Globalization;
using System.Text;

namespace AnimatedArtworkDownloader.Services;

/// <summary>Loose artist-name comparison: case, accents, punctuation and "&amp;"/"and" differences are ignored.</summary>
public static class ArtistNameMatcher
{
    private static readonly HashSet<string> CompilationArtists = new(StringComparer.Ordinal)
    {
        "various artists", "various", "va", "varios artistas", "varios", "verschiedene interpreten",
        "artistes divers", "vários artistas", "varios interpretes", "unknown artist", "[unknown]"
    };

    public static string Normalize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var decomposed = name.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        var lastWasSpace = true;

        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (c == '&')
            {
                if (!lastWasSpace) builder.Append(' ');
                builder.Append("and ");
                lastWasSpace = true;
                continue;
            }

            if (char.IsLetterOrDigit(c))
            {
                builder.Append(c);
                lastWasSpace = false;
            }
            else if (!lastWasSpace)
            {
                builder.Append(' ');
                lastWasSpace = true;
            }
        }

        return builder.ToString().Trim().Normalize(NormalizationForm.FormC);
    }

    public static bool AreSame(string? a, string? b)
    {
        var na = Normalize(a);
        return na.Length > 0 && na == Normalize(b);
    }

    /// <summary>Same name, or (for names of 6+ characters) at most 2 typos apart, e.g. "Rene Gonzales" vs "René González".</summary>
    public static bool AreSimilar(string? a, string? b)
    {
        var na = Normalize(a);
        var nb = Normalize(b);
        if (na.Length == 0 || nb.Length == 0) return false;
        if (na == nb) return true;
        if (Math.Min(na.Length, nb.Length) < 6 || Math.Abs(na.Length - nb.Length) > 2) return false;
        return EditDistance(na, nb) <= 2;
    }

    private static int EditDistance(string a, string b)
    {
        // Optimal string alignment distance (Levenshtein plus adjacent transpositions).
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        }
        return d[a.Length, b.Length];
    }

    public static bool IsCompilationArtist(string? name)
    {
        var raw = name?.Trim().ToLowerInvariant() ?? string.Empty;
        return CompilationArtists.Contains(raw) || CompilationArtists.Contains(Normalize(name));
    }
}
