using System.Text.Json.Nodes;
using AnimatedArtworkDownloader.Configuration;
using AnimatedArtworkDownloader.Models;
using AnimatedArtworkDownloader.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

public class NameMatcherTests
{
    [Theory]
    [InlineData("CeCe Winans", "cece winans")]
    [InlineData("Kevin Jones & Charity Gayle", "Kevin Jones and Charity Gayle")]
    [InlineData("Alex Zurdo", "Álex Zurdo")]
    [InlineData("André Aquino", "Andre Aquino")]
    [InlineData("Wham!", "Wham")]
    [InlineData("For Always_ The Best", "For Always: The Best")]
    [InlineData("UPPERROOM", "UpperRoom")]
    public void Same(string a, string b) => Assert.True(ArtistNameMatcher.AreSame(a, b));

    [Theory]
    [InlineData("CeCe Winans", "BeBe & CeCe Winans")]
    [InlineData("Alex Marquez", "Alex Marquez Oficial")]
    [InlineData("", "")]
    public void Different(string a, string b) => Assert.False(ArtistNameMatcher.AreSame(a, b));

    [Fact]
    public void Compilations()
    {
        Assert.True(ArtistNameMatcher.IsCompilationArtist("Various Artists"));
        Assert.True(ArtistNameMatcher.IsCompilationArtist("Varios Artistas"));
        Assert.False(ArtistNameMatcher.IsCompilationArtist("Various Cruelties"));
    }
}

public class AppleParsingTests
{
    private static JsonNode Artist(string editorialVideoJson) => JsonNode.Parse(
        """{"data":[{"id":"1","type":"artists","attributes":{"name":"CeCe Winans","editorialVideo":""" + editorialVideoJson + "}}]}")!;

    [Fact]
    public void PrefersSquare()
    {
        var r = AppleMusicArtistClient.ParseArtistResponse(Artist("""
            {"motionArtistWide16x9":{"video":"https://x/wide.m3u8","previewFrame":{}},
             "motionArtistSquare1x1":{"video":"https://x/sq.m3u8","previewFrame":{}},
             "motionArtistFullscreen16x9":{"video":"https://x/full.m3u8"}}
            """), "1", "CeCe Winans");
        Assert.Equal(ArtistMotionStatus.Found, r.Status);
        Assert.Equal("https://x/sq.m3u8", r.PlaylistUrl);
        Assert.Equal("motionArtistSquare1x1", r.VideoKey);
    }

    [Fact]
    public void FallsBackToWide()
    {
        var r = AppleMusicArtistClient.ParseArtistResponse(Artist("""{"motionArtistWide16x9":{"video":"https://x/wide.m3u8"}}"""), "1", "X");
        Assert.Equal("https://x/wide.m3u8", r.PlaylistUrl);
    }

    [Fact]
    public void UnknownKeysPreferSquareLooking()
    {
        var r = AppleMusicArtistClient.ParseArtistResponse(Artist("""{"motionFoo16x9":{"video":"https://x/a.m3u8"},"motionFooSquare":{"video":"https://x/b.m3u8"}}"""), "1", "X");
        Assert.Equal("https://x/b.m3u8", r.PlaylistUrl);
    }

    [Fact]
    public void NoEditorialVideoIsNotFound()
    {
        var json = JsonNode.Parse("""{"data":[{"id":"1","attributes":{"name":"Nobody"}}]}""");
        var r = AppleMusicArtistClient.ParseArtistResponse(json, "1", "Nobody");
        Assert.Equal(ArtistMotionStatus.NotFound, r.Status);
        Assert.Equal("1", r.AppleArtistId);
    }

    [Fact]
    public void GarbageIsError()
        => Assert.Equal(ArtistMotionStatus.Error, AppleMusicArtistClient.ParseArtistResponse(JsonNode.Parse("""{"errors":[]}"""), "1", "X").Status);

    [Fact]
    public void ItunesPicksExactMatchNotFirst()
    {
        var json = JsonNode.Parse("""
            {"resultCount":3,"results":[
              {"wrapperType":"artist","artistType":"Artist","artistName":"BeBe & CeCe Winans","artistId":111},
              {"wrapperType":"artist","artistType":"Artist","artistName":"CeCe Winans","artistId":222},
              {"wrapperType":"artist","artistType":"Artist","artistName":"CeCe Winans","artistId":333}]}
            """);
        var r = AppleMusicArtistClient.PickArtistFromItunesResults(json, "Cece Winans");
        Assert.Equal(("222", "CeCe Winans"), r);
        Assert.Null(AppleMusicArtistClient.PickArtistFromItunesResults(json, "Whitney Houston"));
    }
}

public class TargetTests
{
    private const string Root = "/music";

    [Fact]
    public void SingleArtistFolder()
    {
        var t = ArtistScanner.BuildTargets(Root, [("/music/Sinach/A", "Sinach"), ("/music/Sinach/B", "Sinach")]);
        var a = Assert.Single(t);
        Assert.Equal(["/music/Sinach"], a.OutputDirectories);
    }

    [Fact]
    public void SingleAlbumStillUsesArtistFolder()
    {
        var a = Assert.Single(ArtistScanner.BuildTargets(Root, [("/music/Sinach/A", "Sinach")]));
        Assert.Equal(["/music/Sinach"], a.OutputDirectories);
    }

    [Fact]
    public void SplitArtistGetsBothFoldersPlusAlbumFallback()
    {
        var a = Assert.Single(ArtistScanner.BuildTargets(Root, [
            ("/music/CeCe Winans/Believe For It", "CeCe Winans"),
            ("/music/CeCe Winans/Alone In His Presence", "CeCe Winans"),
            ("/music/octo-fiesta-downloads/CeCe Winans/More Than This", "CeCe Winans")]));
        Assert.Equal([
            "/music/CeCe Winans",
            "/music/octo-fiesta-downloads/CeCe Winans",
            "/music/CeCe Winans/Alone In His Presence"], a.OutputDirectories);
    }

    [Fact]
    public void DiscSubfolders()
    {
        var a = Assert.Single(ArtistScanner.BuildTargets(Root, [("/music/Mariah Carey/Merry Christmas/CD1", "Mariah Carey"), ("/music/Mariah Carey/Merry Christmas/CD2", "Mariah Carey")]));
        Assert.Equal(["/music/Mariah Carey"], a.OutputDirectories);
    }

    [Fact]
    public void AudioDirectlyInArtistFolder()
    {
        // Navidrome's artist folder would be the library root, so it can only find album/artist.* - which is the same folder here.
        var a = Assert.Single(ArtistScanner.BuildTargets(Root, [("/music/Alison", "Alison")]));
        Assert.Equal(["/music/Alison"], a.OutputDirectories);
    }

    [Fact]
    public void SkipsCompilationsAndArtistsWithoutOwnFolder()
    {
        var t = ArtistScanner.BuildTargets(Root, [
            ("/music/Christmas Hits/A", "Various Artists"),
            ("/music/CeCe Winans/Duets", "BeBe & CeCe Winans")]);
        Assert.Empty(t);
    }

    [Fact]
    public void AlbumNamedAfterArtist()
    {
        var a = Assert.Single(ArtistScanner.BuildTargets(Root, [("/music/CeCe Winans/CeCe Winans", "CeCe Winans"), ("/music/CeCe Winans/Believe For It", "CeCe Winans")]));
        Assert.Equal(["/music/CeCe Winans"], a.OutputDirectories);
    }

    [Fact]
    public void MisspelledFolderIsNearMatch()
    {
        var a = Assert.Single(ArtistScanner.BuildTargets(Root, [("/music/Rene Gonzales/Vivo", "René González"), ("/music/Rene Gonzales/Mi Vida", "René González")]));
        Assert.Equal(["/music/Rene Gonzales"], a.OutputDirectories);
        // Near match is not allowed for short names or bigger differences.
        Assert.Empty(ArtistScanner.BuildTargets(Root, [("/music/Melissa/A", "Melissa Quiles")]));
        Assert.Empty(ArtistScanner.BuildTargets(Root, [("/music/Alex Marquez Oficial/A", "Alex Marquez")]));
    }

    [Fact]
    public void TagSpellingVariantsMerge()
    {
        var a = Assert.Single(ArtistScanner.BuildTargets(Root, [("/music/UPPERROOM/A", "UPPERROOM"), ("/music/UPPERROOM/B", "UPPERROOM"), ("/music/UPPERROOM/C", "UpperRoom")]));
        Assert.Equal("UPPERROOM", a.ArtistName);
        Assert.Equal(3, a.AlbumCount);
    }
}

public class OptionsTests
{
    [Fact]
    public void ArtistFilterChain()
    {
        var cfg = Options.Create(new SyncConfig { ArtistMaxSize = 720, ArtistMaxFps = 0, WebpQuality = 50 });
        var o = new ArtistSyncOrchestrator(null!, null!, null!, null!, cfg, NullLogger<ArtistSyncOrchestrator>.Instance).BuildConversionOptions();
        Assert.Equal("crop='min(iw,ih)':'min(iw,ih)',scale='min(iw,720)':-2:flags=lanczos", o.VideoFilter);
        Assert.Equal(720, o.MinVariantResolution);
        Assert.Equal(50, o.Quality);

        cfg.Value.ArtistMaxFps = 24; cfg.Value.ArtistWebpQuality = 60; cfg.Value.ArtistMaxSize = 0;
        o = new ArtistSyncOrchestrator(null!, null!, null!, null!, cfg, NullLogger<ArtistSyncOrchestrator>.Instance).BuildConversionOptions();
        Assert.Equal("crop='min(iw,ih)':'min(iw,ih)',fps=24", o.VideoFilter);
        Assert.Equal(1000, o.MinVariantResolution);
        Assert.Equal(60, o.Quality);
    }
}

public class CatalogSearchTests
{
    [Fact]
    public void PicksExactNameFromCatalogSearch()
    {
        var json = JsonNode.Parse("""
            {"results":{"artists":{"href":"/v1/catalog/us/search?term=bon%20jovi&types=artists","data":[
              {"id":"1","type":"artists","attributes":{"name":"Jon Bon Jovi"}},
              {"id":"155814","type":"artists","attributes":{"name":"Bon Jovi"}}]}}}
            """);
        Assert.Equal(("155814", "Bon Jovi"), AppleMusicArtistClient.PickArtistFromCatalogSearch(json, "bon jovi"));
        Assert.Null(AppleMusicArtistClient.PickArtistFromCatalogSearch(json, "Richie Sambora"));
        Assert.Null(AppleMusicArtistClient.PickArtistFromCatalogSearch(JsonNode.Parse("""{"results":{}}"""), "Bon Jovi"));
    }
}
