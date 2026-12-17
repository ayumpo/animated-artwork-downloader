using AnimatedArtworkDownloader.Services;
using Xunit;

public class AlbumMatchTests
{
    [Theory]
    [InlineData("Slippery When Wet (Deluxe Edition)", "Slippery When Wet")]
    [InlineData("More Than This", "More Than This (Deluxe Edition)")]
    [InlineData("Sleepwalk", "Sleepwalk (Remastered 2010) - Single")]
    [InlineData("Pintándote", "Pintándote (Acústico) - Single")]
    [InlineData("Believe For It", "Believe For It (Live)")]
    public void DifferentEditionsAreRejected(string requested, string matched)
    {
        Assert.False(AlbumMatchVerifier.IsSameEdition(requested, matched));
        Assert.NotNull(AlbumMatchVerifier.RejectReason("Artist", requested, "Artist", matched));
    }

    [Theory]
    [InlineData("Slippery When Wet", "Slippery When Wet")]
    [InlineData("Believe For It (Deluxe Edition)", "Believe For It (Deluxe Version)")]
    [InlineData("Avivamiento (En Vivo)", "Avivamiento (Live)")]
    [InlineData("Classic Christmas", "Classic Christmas - Single")]
    [InlineData("The Winter Album (Remastered)", "The Winter Album (2023 Remaster)")]
    public void SameEditionsAreAccepted(string requested, string matched)
        => Assert.Null(AlbumMatchVerifier.RejectReason("Artist", requested, "Artist", matched));

    [Theory]
    [InlineData("FUNKY", "Lenier")]
    [InlineData("May the Lord Studio", "Hillsong Chapel")]
    [InlineData("Coldplay", "Minnz Piano")]
    public void DifferentArtistsAreRejected(string requested, string matched)
        => Assert.NotNull(AlbumMatchVerifier.RejectReason(requested, "Album", matched, "Album"));

    [Theory]
    [InlineData("Bon Jovi", "Bon Jovi")]
    [InlineData("Elevation Worship", "Elevation Worship & Maverick City Music")]
    [InlineData("Gabriel EMC & Jay Kalyl", "Gabriel EMC")]
    [InlineData("Rene Gonzalez", "René González")]
    public void SameOrOverlappingArtistsAreAccepted(string requested, string matched)
        => Assert.True(AlbumMatchVerifier.IsSameArtist(requested, matched));

    [Fact]
    public void MissingApiFieldsDoNotReject()
        => Assert.Null(AlbumMatchVerifier.RejectReason("Bon Jovi", "Slippery When Wet", null, null));

    [Theory]
    [InlineData("https://music.apple.com/us/album/slippery-when-wet/1422954626", "1422954626")]
    [InlineData("music.apple.com/album/1794889301", "1794889301")]
    [InlineData("Downloaded from https://music.apple.com/us/album/x/1422954626?i=1422954644", "1422954626")]
    [InlineData("no link here", null)]
    public void AlbumIdFromText(string text, string? expected)
        => Assert.Equal(expected, AppleMusicAlbumIdReader.FromText(text));
}
