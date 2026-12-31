using AntigravityUsageTray.Antigravity;

namespace AntigravityUsageTray.Tests;

public sealed class StorageTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "agy-tray-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private string PathFor(string fileName) => Path.Combine(directory, fileName);

    [Fact]
    public void Cache_RoundTripsASnapshot()
    {
        var resetsAt = new DateTimeOffset(2027, 1, 7, 7, 31, 13, TimeSpan.Zero);
        var snapshot = new UsageSnapshot(
            "Antigravity Starter Quota",
            [new QuotaGroup("Gemini Models", "Gemini Helium", [new QuotaBucket("Weekly limit", "weekly", 0.43, resetsAt)])],
            [new ModelQuota("Gemini Helium", 0.43, null), new ModelQuota("Claude Opus 5.5", null, "Pay-as-you-go")],
            new DateTimeOffset(2027, 1, 1, 10, 0, 0, TimeSpan.Zero));

        UsageCache.Save(snapshot, PathFor("cache.json"));
        var loaded = UsageCache.TryLoad(PathFor("cache.json"))!;

        Assert.Equal(snapshot.Plan, loaded.Plan);
        Assert.Equal(snapshot.FetchedAt, loaded.FetchedAt);
        Assert.Equal(snapshot.Groups[0].Name, loaded.Groups[0].Name);
        Assert.Equal(snapshot.Groups[0].Members, loaded.Groups[0].Members);
        Assert.Equal(snapshot.Groups[0].Buckets, loaded.Groups[0].Buckets);
        Assert.Equal(snapshot.Models, loaded.Models);
    }

    [Fact]
    public void Cache_IsAbsentBeforeTheFirstSave()
    {
        Assert.Null(UsageCache.TryLoad(PathFor("cache.json")));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"Plan":"x","Groups":[{"Name":"g"}],"Models":[]}""")]
    public void Cache_IgnoresACorruptOrOutdatedFile(string content)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(PathFor("cache.json"), content);

        Assert.Null(UsageCache.TryLoad(PathFor("cache.json")));
    }

    [Fact]
    public void Settings_HaveSensibleDefaults()
    {
        var settings = UserSettings.Load(PathFor("settings.json"));

        Assert.Equal(1, settings.RefreshIntervalMinutes);
        Assert.Equal(TimeSpan.FromMinutes(1), settings.RefreshInterval);
        Assert.Equal(0.85, settings.WindowOpacity);
        Assert.True(settings.StartWithWindows);
        Assert.Equal(TrayIconColor.Auto, settings.TrayColor);
        Assert.False(settings.ShowRemaining);
        Assert.False(settings.ShowDecimal);
    }

    [Fact]
    public void Settings_RoundTrip()
    {
        var settings = new UserSettings
        {
            RefreshIntervalMinutes = 15,
            WindowOpacity = 0.5,
            StartWithWindows = false,
            TrayColor = TrayIconColor.Black,
            ShowRemaining = true,
            ShowDecimal = true,
        };

        settings.Save(PathFor("settings.json"));
        var loaded = UserSettings.Load(PathFor("settings.json"));

        Assert.Equal(15, loaded.RefreshIntervalMinutes);
        Assert.Equal(0.5, loaded.WindowOpacity);
        Assert.False(loaded.StartWithWindows);
        Assert.Equal(TrayIconColor.Black, loaded.TrayColor);
        Assert.True(loaded.ShowRemaining);
        Assert.True(loaded.ShowDecimal);
        Assert.Contains("\"TrayColor\": \"Black\"", File.ReadAllText(PathFor("settings.json")));
    }

    [Fact]
    public void Settings_ClampHandEditedValues()
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(PathFor("settings.json"), """{"RefreshIntervalMinutes":0,"WindowOpacity":7}""");

        var settings = UserSettings.Load(PathFor("settings.json"));

        Assert.Equal(1, settings.RefreshIntervalMinutes);
        Assert.Equal(1.0, settings.WindowOpacity);
    }

    [Fact]
    public void Settings_FallBackToDefaultsWhenTheFileIsCorrupt()
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(PathFor("settings.json"), "{ nope");

        Assert.Equal(1, UserSettings.Load(PathFor("settings.json")).RefreshIntervalMinutes);
    }
}
