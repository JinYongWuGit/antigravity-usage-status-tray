using AntigravityUsageTray.Antigravity;

namespace AntigravityUsageTray.Tests;

public sealed class HubDiscoveryTests : IDisposable
{
    private readonly string geminiHome = Path.Combine(Path.GetTempPath(), "agy-tray-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(geminiHome))
        {
            Directory.Delete(geminiHome, recursive: true);
        }
    }

    private string WriteDescriptor(string appDir, string fileName, string json)
    {
        var daemonDir = Path.Combine(geminiHome, appDir, "daemon");
        Directory.CreateDirectory(daemonDir);
        var path = Path.Combine(daemonDir, fileName);
        File.WriteAllText(path, json);
        return path;
    }

    private static string Descriptor(int pid, int httpPort = 0, int httpsPort = 0, string token = "token") =>
        $$"""{"pid":{{pid}},"httpsPort":{{httpsPort}},"httpPort":{{httpPort}},"lsVersion":"2.43.0","csrfToken":"{{token}}","subclientType":"hub"}""";

    [Fact]
    public void ParseDescriptor_ReadsAnHttpHub()
    {
        var hub = HubDiscovery.ParseDescriptor(Descriptor(pid: 4242, httpPort: 56910, token: "secret"))!;

        Assert.Equal(4242, hub.ProcessId);
        Assert.Equal(new Uri("http://127.0.0.1:56910/"), hub.BaseAddress);
        Assert.Equal("secret", hub.CsrfToken);
    }

    [Fact]
    public void ParseDescriptor_UsesHttpsWhenThereIsNoHttpPort()
    {
        var hub = HubDiscovery.ParseDescriptor(Descriptor(pid: 1, httpsPort: 44300))!;

        Assert.Equal(new Uri("https://127.0.0.1:44300/"), hub.BaseAddress);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"pid":1,"httpPort":5000}""")]
    [InlineData("""{"pid":1,"httpPort":5000,"csrfToken":""}""")]
    [InlineData("""{"pid":0,"httpPort":5000,"csrfToken":"t"}""")]
    [InlineData("""{"pid":1,"httpPort":0,"httpsPort":0,"csrfToken":"t"}""")]
    [InlineData("""{"pid":1,"httpPort":70000,"csrfToken":"t"}""")]
    public void ParseDescriptor_RejectsUnusableDescriptors(string json)
    {
        Assert.Null(HubDiscovery.ParseDescriptor(json));
    }

    [Fact]
    public void ToString_DoesNotRevealTheToken()
    {
        var hub = HubDiscovery.ParseDescriptor(Descriptor(pid: 7, httpPort: 5000, token: "very-secret"))!;

        Assert.DoesNotContain("very-secret", hub.ToString());
    }

    [Theory]
    [InlineData("agy", true)]
    [InlineData("language_server_windows_x64", true)]
    [InlineData("Antigravity IDE", true)]
    [InlineData("chrome", false)]
    [InlineData("svchost", false)]
    public void LooksLikeHub_RecognisesAntigravityProcesses(string processName, bool expected)
    {
        Assert.Equal(expected, HubDiscovery.LooksLikeHub(processName));
    }

    [Fact]
    public void FindLiveHubs_FindsNoLiveHubForAProcessIdThatIsNotRunning()
    {
        // Uses the real liveness check: process ids are multiples of 4 on Windows, so this one cannot exist.
        WriteDescriptor("antigravity", "hub_1.json", Descriptor(pid: 2_000_000_001, httpPort: 5001));

        Assert.Empty(HubDiscovery.FindLiveHubs(geminiHome, HubDiscovery.IsHubProcessAlive));
    }

    [Fact]
    public void IsHubProcessAlive_RejectsALiveProcessThatIsNotAHub()
    {
        // The test host is certainly running, and certainly not Antigravity.
        Assert.False(HubDiscovery.IsHubProcessAlive(Environment.ProcessId));
    }

    [Fact]
    public void FindLiveHubs_SkipsHubsWhoseProcessIsGone()
    {
        WriteDescriptor("antigravity", "hub_1.json", Descriptor(pid: 100, httpPort: 5001));
        WriteDescriptor("antigravity", "hub_2.json", Descriptor(pid: 200, httpPort: 5002));

        var hubs = HubDiscovery.FindLiveHubs(geminiHome, pid => pid == 200);

        Assert.Equal(200, Assert.Single(hubs).ProcessId);
    }

    [Fact]
    public void FindLiveHubs_ListsTheNewestHubFirst()
    {
        var older = WriteDescriptor("antigravity", "hub_1.json", Descriptor(pid: 100, httpPort: 5001));
        var newer = WriteDescriptor("antigravity", "hub_2.json", Descriptor(pid: 200, httpPort: 5002));
        File.SetLastWriteTimeUtc(older, new DateTime(2027, 1, 1, 8, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(newer, new DateTime(2027, 1, 1, 9, 0, 0, DateTimeKind.Utc));

        var hubs = HubDiscovery.FindLiveHubs(geminiHome, _ => true);

        Assert.Equal([200, 100], hubs.Select(hub => hub.ProcessId));
    }

    [Fact]
    public void FindLiveHubs_LooksInEveryAntigravityFolderAndIgnoresBadFiles()
    {
        WriteDescriptor("antigravity", "hub_1.json", Descriptor(pid: 100, httpPort: 5001));
        WriteDescriptor("antigravity-cli", "hub_2.json", Descriptor(pid: 200, httpPort: 5002));
        WriteDescriptor("antigravity", "broken.json", "{ nope");
        WriteDescriptor("something-else", "hub_3.json", Descriptor(pid: 300, httpPort: 5003));

        var hubs = HubDiscovery.FindLiveHubs(geminiHome, _ => true);

        Assert.Equal([100, 200], hubs.Select(hub => hub.ProcessId).OrderBy(pid => pid));
    }

    [Fact]
    public void FindLiveHubs_ReturnsNothingWhenAntigravityWasNeverInstalled()
    {
        Assert.Empty(HubDiscovery.FindLiveHubs(geminiHome, _ => true));
    }
}
