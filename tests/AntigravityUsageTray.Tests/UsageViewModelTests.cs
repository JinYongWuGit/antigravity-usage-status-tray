using AntigravityUsageTray.Antigravity;

namespace AntigravityUsageTray.Tests;

public class UsageViewModelTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 10, 0, 0, TimeSpan.Zero);

    private static UsageViewModel CreateViewModel() => new(() => Now);

    private static QuotaGroup Group(string name, params QuotaBucket[] buckets) => new(name, null, buckets);

    private static QuotaBucket Weekly(double remaining, DateTimeOffset? resetsAt = null) =>
        new("Weekly limit", "weekly", remaining, resetsAt ?? Now.AddDays(6).AddHours(21.5));

    private static UsageSnapshot Snapshot(params QuotaGroup[] groups) =>
        new("Antigravity Starter Quota", groups, Array.Empty<ModelQuota>(), Now.AddMinutes(-2));

    [Fact]
    public void BeforeAnyData_ShowsPlaceholders()
    {
        var viewModel = CreateViewModel();

        Assert.False(viewModel.HasData);
        Assert.Equal("--", viewModel.IconText);
        Assert.Equal("No usage data", viewModel.HeadlineText);
        Assert.Equal("", viewModel.HeadlineResetText);
        Assert.Empty(viewModel.Groups);
        Assert.Empty(viewModel.Models);
        Assert.Equal("", viewModel.UpdatedText);
    }

    [Fact]
    public void IconText_ShowsThePercentageUsedByDefault()
    {
        var viewModel = CreateViewModel();
        viewModel.Apply(Snapshot(Group("Gemini Models", Weekly(0.430852))));

        Assert.Equal("57", viewModel.IconText);
        Assert.Equal("57% used", viewModel.HeadlineText);
    }

    [Fact]
    public void IconText_ShowsThePercentageLeftWhenAsked()
    {
        var viewModel = CreateViewModel();
        viewModel.Apply(Snapshot(Group("Gemini Models", Weekly(0.430852))));

        viewModel.ShowRemaining = true;

        Assert.Equal("43", viewModel.IconText);
        Assert.Equal("43% left", viewModel.HeadlineText);
    }

    [Fact]
    public void IconText_AddsADecimalWhenAsked()
    {
        var viewModel = CreateViewModel();
        viewModel.Apply(Snapshot(Group("Gemini Models", Weekly(0.430852))));

        viewModel.ShowDecimal = true;

        Assert.Equal("56.9", viewModel.IconText);
    }

    [Fact]
    public void Headline_IsTheLimitClosestToRunningOut()
    {
        var viewModel = CreateViewModel();
        viewModel.Apply(Snapshot(
            Group("Gemini Models", Weekly(0.80), new QuotaBucket("5-hour limit", "5h", 0.25, Now.AddHours(2))),
            Group("Claude Models", Weekly(0.60))));

        Assert.Equal("75", viewModel.IconText);
        Assert.Equal("resets in 2h 0m", viewModel.HeadlineResetText);
        Assert.Equal("Antigravity: 75% used · Gemini Models 5-hour limit · resets in 2h 0m", viewModel.SummaryText);
    }

    [Fact]
    public void SummaryText_ExplainsTheWaitWhenThereIsNoData()
    {
        var viewModel = CreateViewModel();

        viewModel.SetConnection(hubRunning: false);
        Assert.Equal("Antigravity usage: waiting for Antigravity to start", viewModel.SummaryText);

        viewModel.SetConnection(hubRunning: true, "not signed in");
        Assert.Equal("Antigravity usage: no data yet", viewModel.SummaryText);
    }

    [Fact]
    public void Groups_DescribeEveryLimit()
    {
        var viewModel = CreateViewModel();
        viewModel.Apply(Snapshot(new QuotaGroup("Gemini Models", "Gemini Helium, Gemini Hydrogen", [Weekly(0.430852)])));

        var group = Assert.Single(viewModel.Groups);
        Assert.Equal("Gemini Models", group.Name);
        Assert.True(group.HasMembers);

        var limit = Assert.Single(group.Limits);
        Assert.Equal("Weekly limit", limit.Label);
        Assert.Equal("57% used", limit.UsedText);
        Assert.Equal("43% left", limit.LeftText);
        Assert.Equal(56.9148, limit.UsedPercent, 4);
        Assert.StartsWith("Resets in 6d 21h · ", limit.ResetText);
    }

    [Fact]
    public void Limit_SaysWhenItsWindowHasAlreadyReset()
    {
        var viewModel = CreateViewModel();
        viewModel.Apply(Snapshot(Group("Gemini Models", Weekly(0.1, resetsAt: Now.AddHours(-3)))));

        Assert.Equal("Window has reset since the last update", viewModel.Groups[0].Limits[0].ResetText);
        Assert.Equal("has reset", viewModel.HeadlineResetText);
    }

    [Theory]
    [InlineData(0.50, "#10B981")]
    [InlineData(0.31, "#10B981")]
    [InlineData(0.30, "#F59E0B")]
    [InlineData(0.11, "#F59E0B")]
    [InlineData(0.10, "#EF4444")]
    [InlineData(0.00, "#EF4444")]
    public void Limit_BarTurnsAmberThenRedAsQuotaRunsOut(double remaining, string expectedColor)
    {
        var viewModel = CreateViewModel();
        viewModel.Apply(Snapshot(Group("Gemini Models", Weekly(remaining))));

        Assert.Equal(expectedColor, viewModel.Groups[0].Limits[0].BarColor);
    }

    [Fact]
    public void Models_ShowQuotaLeftOrTheReasonTheyAreUnavailable()
    {
        var viewModel = CreateViewModel();
        viewModel.Apply(new UsageSnapshot(
            null,
            Array.Empty<QuotaGroup>(),
            [
                new ModelQuota("Gemini Helium", 0.43, null),
                new ModelQuota("Claude Opus 5.5", null, "Pay-as-you-go"),
                new ModelQuota("Gemini Local", null, null),
            ],
            Now));

        Assert.True(viewModel.HasModels);
        Assert.Equal(["43% left", "Pay-as-you-go", "No limit reported"], viewModel.Models.Select(model => model.Status));
        Assert.Equal([true, false, true], viewModel.Models.Select(model => model.IsAvailable));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Connection_Live(string? noError)
    {
        var viewModel = CreateViewModel();
        viewModel.Apply(Snapshot(Group("Gemini Models", Weekly(0.5))));

        viewModel.SetConnection(hubRunning: true, noError);

        Assert.False(viewModel.IsPaused);
        Assert.Equal("Live", viewModel.StatusText);
        Assert.False(viewModel.HasNotice);
    }

    [Fact]
    public void Connection_PausedKeepsTheLastKnownNumbers()
    {
        var viewModel = CreateViewModel();
        viewModel.Apply(Snapshot(Group("Gemini Models", Weekly(0.5))));

        viewModel.SetConnection(hubRunning: false);

        Assert.True(viewModel.IsPaused);
        Assert.Equal("Paused", viewModel.StatusText);
        Assert.Equal("50", viewModel.IconText);
        Assert.Equal("Antigravity is not running. Showing the last known values.", viewModel.NoticeText);
    }

    [Fact]
    public void Connection_ErrorShowsTheReason()
    {
        var viewModel = CreateViewModel();

        viewModel.SetConnection(hubRunning: true, "Check that you are signed in.");

        Assert.False(viewModel.IsPaused);
        Assert.Equal("No data", viewModel.StatusText);
        Assert.Equal("Check that you are signed in.", viewModel.NoticeText);
        Assert.Equal("Check that you are signed in.", viewModel.StatusToolTip);
    }

    [Fact]
    public void Connection_AStoppedHubClearsAnEarlierError()
    {
        var viewModel = CreateViewModel();
        viewModel.SetConnection(hubRunning: true, "boom");

        viewModel.SetConnection(hubRunning: false);

        Assert.Equal("Start Antigravity and sign in to see your usage.", viewModel.NoticeText);
    }

    [Fact]
    public void UpdatedText_ShowsTheTimeOfTheReading()
    {
        var viewModel = CreateViewModel();
        viewModel.Apply(Snapshot(Group("Gemini Models", Weekly(0.5))));

        Assert.Equal($"Updated {Now.AddMinutes(-2).ToLocalTime():HH:mm}", viewModel.UpdatedText);
    }

    [Fact]
    public void EveryChange_RefreshesAllBindings()
    {
        var viewModel = CreateViewModel();
        var notifications = new List<string?>();
        viewModel.PropertyChanged += (_, e) => notifications.Add(e.PropertyName);

        viewModel.Apply(Snapshot(Group("Gemini Models", Weekly(0.5))));
        viewModel.SetConnection(hubRunning: true);
        viewModel.ShowRemaining = true;
        viewModel.IsExpanded = true;

        // An empty property name tells WPF to re-read every binding.
        Assert.Equal(["", "", "", ""], notifications);
        Assert.Equal("▲", viewModel.ExpandArrowText);
    }
}
