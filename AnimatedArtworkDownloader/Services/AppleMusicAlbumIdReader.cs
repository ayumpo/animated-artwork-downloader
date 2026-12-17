using System.Text.RegularExpressions;

namespace AnimatedArtworkDownloader.Services;

/// <summary>
/// Reads the Apple Music album id from an audio file's tags when it has one: the iTunes "plID" atom
/// (files bought from or downloaded via Apple Music), a custom tag such as ITUNESALBUMID, or a
/// music.apple.com album link in the comment. With the id the exact release can be looked up.
/// </summary>
public static partial class AppleMusicAlbumIdReader
{
    private static readonly string[] CustomTagNames =
        ["ITUNESALBUMID", "ITUNES_ALBUM_ID", "APPLE_MUSIC_ALBUM_ID", "APPLEMUSICALBUMID", "ITUNES ALBUM ID"];

    [GeneratedRegex(@"music\.apple\.com/(?:[a-z]{2}/)?album/(?:[^/\s?]+/)?(\d{5,})", RegexOptions.IgnoreCase)]
    private static partial Regex AlbumUrlRegex();

    [GeneratedRegex(@"^\d{5,}$")]
    private static partial Regex NumericIdRegex();

    public static string? TryRead(TagLib.File file)
    {
        try
        {
            // 1. iTunes plID atom in MP4/M4A files.
            if (file.GetTag(TagLib.TagTypes.Apple) is TagLib.Mpeg4.AppleTag apple)
            {
                foreach (var box in apple.DataBoxes(new TagLib.ReadOnlyByteVector("plID")))
                {
                    if (box.Data.Count is > 0 and <= 8)
                    {
                        var id = box.Data.ToULong();
                        if (id > 0) return id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    }
                }

                foreach (var name in CustomTagNames)
                {
                    if (Clean(apple.GetDashBox("com.apple.iTunes", name)) is { } dashId) return dashId;
                }
            }

            // 2. Custom tags in FLAC/Ogg (Vorbis comments).
            if (file.GetTag(TagLib.TagTypes.Xiph) is TagLib.Ogg.XiphComment xiph)
            {
                foreach (var name in CustomTagNames)
                {
                    if (Clean(xiph.GetFirstField(name)) is { } xiphId) return xiphId;
                }
            }

            // 3. ID3 user text frames in MP3.
            if (file.GetTag(TagLib.TagTypes.Id3v2) is TagLib.Id3v2.Tag id3)
            {
                foreach (var name in CustomTagNames)
                {
                    var frame = TagLib.Id3v2.UserTextInformationFrame.Get(id3, name, false);
                    if (Clean(frame?.Text.FirstOrDefault()) is { } id3Id) return id3Id;
                }
            }

            // 4. An Apple Music album link anywhere in the comment.
            return FromText(file.Tag.Comment);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Extracts an album id from a plain id or a music.apple.com album link.</summary>
    public static string? FromText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var match = AlbumUrlRegex().Match(text);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return NumericIdRegex().IsMatch(trimmed) ? trimmed : FromText(trimmed);
    }
}
