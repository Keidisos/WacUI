using WacUI.Core.Launchpad;

namespace WacUI.Core.Tests.Launchpad;

public sealed class LaunchpadCacheTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "WacUI.Tests." + Guid.NewGuid().ToString("N"));

    private static LaunchpadCacheFile Catalog(params LaunchpadCacheEntry[] apps) =>
        new(LaunchpadCacheFile.CurrentVersion, 64, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), apps);

    [Theory]
    [InlineData(44, 1.0, 48)]
    [InlineData(44, 1.25, 64)]
    [InlineData(44, 1.5, 96)]
    [InlineData(44, 2.0, 96)]
    [InlineData(44, 2.5, 128)]
    [InlineData(44, 0.5, 48)]
    [InlineData(44, 10, 256)]
    public void IconPixelsFor_PicksTheSmallestSizeLargeEnough(double dip, double scale, int expected) =>
        Assert.Equal(expected, LaunchpadCache.IconPixelsFor(dip, scale));

    [Fact]
    public void IconFileName_IsStableCaseInsensitiveAndSizeSpecific()
    {
        var name = LaunchpadCache.IconFileName("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", 64);

        Assert.Equal(name, LaunchpadCache.IconFileName("microsoft.windowscalculator_8WEKYB3D8BBWE!app", 64));
        Assert.NotEqual(name, LaunchpadCache.IconFileName("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", 96));
        Assert.NotEqual(name, LaunchpadCache.IconFileName("Microsoft.Paint_8wekyb3d8bbwe!App", 64));
        Assert.Matches("^[0-9a-f]{20}-64\\.png$", name);
    }

    [Fact]
    public void Serialize_RoundTrips()
    {
        var catalog = Catalog(
            new LaunchpadCacheEntry("Calculatrice", "Calc!App", "abc-64.png", 42),
            new LaunchpadCacheEntry("Paint", "Paint!App", Package: "Paint_8wekyb3d8bbwe", Removable: true),
            new LaunchpadCacheEntry("Edge", "MSEdge", Target: @"C:\Edge\msedge.exe", Arguments: "--flag", Link: @"C:\Start\Edge.lnk"));

        var read = LaunchpadCache.TryDeserialize(LaunchpadCache.Serialize(catalog));

        Assert.NotNull(read);
        Assert.Equal(catalog.IconPixels, read.IconPixels);
        Assert.Equal(catalog.CreatedUtc, read.CreatedUtc);
        Assert.Equal(catalog.Apps, read.Apps);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{\"Version\":99,\"IconPixels\":64,\"CreatedUtc\":\"2026-12-01T00:00:00Z\",\"Apps\":[]}")]
    [InlineData("{\"Version\":2,\"IconPixels\":64,\"CreatedUtc\":\"2026-12-01T00:00:00Z\"}")]
    [InlineData("{\"Version\":1,\"IconPixels\":64,\"CreatedUtc\":\"2026-12-01T00:00:00Z\",\"Apps\":[]}")] // before the app details
    public void TryDeserialize_RejectsInvalidCatalogs(string json) =>
        Assert.Null(LaunchpadCache.TryDeserialize(json));

    [Fact]
    public void TryDeserialize_DropsBlankAppsAndIconPathsOutsideTheFolder()
    {
        const string json = """
            {"Version":2,"IconPixels":64,"CreatedUtc":"2026-12-01T00:00:00Z","Apps":[
              {"Name":"Paint","Id":"Paint!App","Icon":"a-64.png"},
              {"Name":"","Id":"Blank!App"},
              {"Name":"Evil","Id":"Evil!App","Icon":"..\\..\\settings.json"},
              {"Name":"Dots","Id":"Dots!App","Icon":".."}
            ]}
            """;

        var read = LaunchpadCache.TryDeserialize(json);

        Assert.NotNull(read);
        Assert.Equal(["Paint", "Evil", "Dots"], read.Apps.Select(a => a.Name));
        Assert.Equal(["a-64.png", null, null], read.Apps.Select(a => a.Icon));
    }

    [Fact]
    public void WriteThenTryRead_RoundTripsAndLeavesNoTemporaryFile()
    {
        var catalog = Catalog(new LaunchpadCacheEntry("Paint", "Paint!App", "a-64.png", 1));

        LaunchpadCache.Write(_dir, catalog);
        LaunchpadCache.Write(_dir, catalog with { IconPixels = 96 });

        Assert.Equal(96, LaunchpadCache.TryRead(_dir)?.IconPixels);
        Assert.Equal([LaunchpadCache.CatalogFileName], Directory.GetFiles(_dir).Select(Path.GetFileName));
    }

    [Fact]
    public void TryRead_ReturnsNullWithoutCatalog() =>
        Assert.Null(LaunchpadCache.TryRead(_dir));

    [Fact]
    public void UnusedFiles_KeepsTheCatalogAndTheIconsItUses()
    {
        var catalog = Catalog(
            new LaunchpadCacheEntry("Paint", "Paint!App", "a-64.png", 1),
            new LaunchpadCacheEntry("Notes", "Notes!App"));

        var unused = LaunchpadCache.UnusedFiles(
            ["catalog.json", "A-64.PNG", "a-48.png", "removed-64.png", "catalog.json.tmp"], catalog);

        Assert.Equal(["a-48.png", "removed-64.png", "catalog.json.tmp"], unused);
    }

    [Fact]
    public void IsIconStale_AfterTheMaximumAge()
    {
        var now = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);

        Assert.True(LaunchpadCache.IsIconStale(0, now));
        Assert.False(LaunchpadCache.IsIconStale(now.AddDays(-1).Ticks, now));
        Assert.True(LaunchpadCache.IsIconStale((now - LaunchpadCache.IconMaxAge - TimeSpan.FromMinutes(1)).Ticks, now));
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }
}
