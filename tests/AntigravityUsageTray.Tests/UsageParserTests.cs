using AntigravityUsageTray.Antigravity;

namespace AntigravityUsageTray.Tests;

public class UsageParserTests
{
    private static readonly DateTimeOffset FetchedAt = new(2027, 1, 1, 10, 0, 0, TimeSpan.Zero);

    // Shaped like the answers of a hub signed in to an enterprise account.
    private const string QuotaSummary = """
        {"response":{"groups":[{"displayName":"Gemini Models",
          "description":"Models within this group: Gemini Helium, Gemini Hydrogen",
          "buckets":[{"bucketId":"gemini-weekly","displayName":"Weekly Limit Remaining","window":"weekly",
                      "remainingFraction":0.430852,"resetTime":"2027-01-07T07:31:13Z"}]}]}}
        """;

    private const string UserStatus = """
        {"userStatus":{
          "email":"someone@example.com",
          "planStatus":{"planInfo":{"planName":"Pro"}},
          "userTier":{"id":"free-tier","name":"Antigravity Starter Quota"},
          "cascadeModelConfigData":{"clientModelConfigs":[
            {"label":"Gemini Helium (High)","quotaInfo":{"remainingFraction":0.43,"resetTime":"2027-01-07T07:31:13Z"}},
            {"label":"Gemini Helium (Low)","quotaInfo":{"remainingFraction":0.43,"resetTime":"2027-01-07T07:31:13Z"}},
            {"label":"Gemini Hydrogen (High)","quotaInfo":{"remainingFraction":0.43,"resetTime":"2027-01-07T07:31:13Z"}},
            {"label":"Gemini Carbon","disabled":true,"quotaInfo":{},"tagTitle":"Paid plan"},
            {"label":"Claude Opus 5.5","disabled":true,"quotaInfo":{},"tagTitle":"Pay-as-you-go"}
          ]}}}
        """;

    [Fact]
    public void Parse_ReadsGroupedLimits()
    {
        var snapshot = UsageParser.Parse(UserStatus, QuotaSummary, FetchedAt)!;

        var group = Assert.Single(snapshot.Groups);
        Assert.Equal("Gemini Models", group.Name);
        Assert.Equal("Gemini Helium, Gemini Hydrogen", group.Members);

        var bucket = Assert.Single(group.Buckets);
        Assert.Equal("Weekly limit", bucket.Label);
        Assert.Equal("weekly", bucket.Window);
        Assert.Equal(0.430852, bucket.RemainingFraction, 6);
        Assert.Equal(0.569148, bucket.UsedFraction, 6);
        Assert.Equal(new DateTimeOffset(2027, 1, 7, 7, 31, 13, TimeSpan.Zero), bucket.ResetsAt);
        Assert.Equal(FetchedAt, snapshot.FetchedAt);
    }

    [Fact]
    public void Parse_PrefersTheTierNameOverThePlanName()
    {
        var snapshot = UsageParser.Parse(UserStatus, QuotaSummary, FetchedAt)!;

        Assert.Equal("Antigravity Starter Quota", snapshot.Plan);
    }

    [Fact]
    public void Parse_FallsBackToThePlanName()
    {
        const string status = """{"userStatus":{"planStatus":{"planInfo":{"planName":"Pro"}}}}""";

        var snapshot = UsageParser.Parse(status, QuotaSummary, FetchedAt)!;

        Assert.Equal("Pro", snapshot.Plan);
    }

    [Fact]
    public void Parse_FoldsThinkingLevelVariantsIntoOneModel()
    {
        var snapshot = UsageParser.Parse(UserStatus, QuotaSummary, FetchedAt)!;

        Assert.Equal(
            ["Gemini Helium", "Gemini Hydrogen", "Gemini Carbon", "Claude Opus 5.5"],
            snapshot.Models.Select(model => model.Name));
        Assert.Equal(0.43, snapshot.Models[0].RemainingFraction);
        Assert.Null(snapshot.Models[0].Note);
    }

    [Fact]
    public void Parse_KeepsTheTightestVariantOfAModel()
    {
        const string status = """
            {"userStatus":{"cascadeModelConfigData":{"clientModelConfigs":[
              {"label":"Gemini X (High)","quotaInfo":{"remainingFraction":0.8,"resetTime":"2027-01-07T00:00:00Z"}},
              {"label":"Gemini X (Low)","quotaInfo":{"remainingFraction":0.2,"resetTime":"2027-01-07T00:00:00Z"}}
            ]}}}
            """;

        var snapshot = UsageParser.Parse(status, null, FetchedAt)!;

        Assert.Equal(0.2, Assert.Single(snapshot.Models).RemainingFraction);
    }

    [Fact]
    public void Parse_ExplainsWhyADisabledModelIsUnavailable()
    {
        var snapshot = UsageParser.Parse(UserStatus, QuotaSummary, FetchedAt)!;

        var claude = snapshot.Models.Single(model => model.Name == "Claude Opus 5.5");
        Assert.Null(claude.RemainingFraction);
        Assert.Equal("Pay-as-you-go", claude.Note);
    }

    [Fact]
    public void Parse_TreatsAMissingFractionAsExhausted()
    {
        // The hub omits fields that hold their default value, and 0.0 is the default.
        const string summary = """
            {"response":{"groups":[{"displayName":"Gemini Models",
              "buckets":[{"window":"weekly","resetTime":"2027-01-07T07:31:13Z"}]}]}}
            """;

        var snapshot = UsageParser.Parse(null, summary, FetchedAt)!;

        Assert.Equal(0, snapshot.Groups[0].Buckets[0].RemainingFraction);
        Assert.Equal(1, snapshot.Groups[0].Buckets[0].UsedFraction);
    }

    [Fact]
    public void Parse_TreatsAModelWithOnlyAResetTimeAsExhausted()
    {
        const string status = """
            {"userStatus":{"cascadeModelConfigData":{"clientModelConfigs":[
              {"label":"Gemini X","quotaInfo":{"resetTime":"2027-01-07T00:00:00Z"}}
            ]}}}
            """;

        var snapshot = UsageParser.Parse(status, null, FetchedAt)!;

        Assert.Equal(0, snapshot.Models[0].RemainingFraction);
    }

    [Fact]
    public void Parse_ClampsFractionsToTheValidRange()
    {
        const string summary = """
            {"response":{"groups":[{"displayName":"G","buckets":[
              {"window":"weekly","remainingFraction":1.7},
              {"window":"5h","remainingFraction":-0.2}]}]}}
            """;

        var buckets = UsageParser.Parse(null, summary, FetchedAt)!.Groups[0].Buckets;

        Assert.Equal(1, buckets[0].RemainingFraction);
        Assert.Equal(0, buckets[1].RemainingFraction);
    }

    [Fact]
    public void Parse_BuildsLimitsFromModelsWhenThereIsNoSummary()
    {
        var snapshot = UsageParser.Parse(UserStatus, null, FetchedAt)!;

        // Only models that report a quota become limits; disabled ones do not.
        Assert.Equal(["Gemini Helium", "Gemini Hydrogen"], snapshot.Groups.Select(group => group.Name));
        var bucket = Assert.Single(snapshot.Groups[0].Buckets);
        Assert.Equal(0.43, bucket.RemainingFraction);
        Assert.Equal(new DateTimeOffset(2027, 1, 7, 7, 31, 13, TimeSpan.Zero), bucket.ResetsAt);
    }

    [Fact]
    public void Parse_ReadsLimitsWhenTheUserStatusCallFailed()
    {
        var snapshot = UsageParser.Parse(null, QuotaSummary, FetchedAt)!;

        Assert.Single(snapshot.Groups);
        Assert.Empty(snapshot.Models);
        Assert.Null(snapshot.Plan);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("not json", "{")]
    [InlineData("{}", "{}")]
    [InlineData("""{"userStatus":{}}""", """{"response":{"groups":[]}}""")]
    [InlineData("[]", "42")]
    [InlineData("""{"userStatus":{"cascadeModelConfigData":{"clientModelConfigs":[1,"x",null]}}}""", """{"response":{"groups":[1,{"buckets":["x"]}]}}""")]
    public void Parse_ReturnsNullWhenThereIsNoQuotaInformation(string? userStatus, string? quotaSummary)
    {
        Assert.Null(UsageParser.Parse(userStatus, quotaSummary, FetchedAt));
    }

    [Theory]
    [InlineData("weekly", "Weekly Limit Remaining", "Weekly limit")]
    [InlineData("5h", "5 Hour Limit Remaining", "5-hour limit")]
    [InlineData("monthly", "Monthly Limit Remaining", "Monthly Limit")]
    [InlineData("", "Requests", "Requests")]
    [InlineData("", null, "Limit")]
    public void WindowLabel_NamesTheWindow(string window, string? displayName, string expected)
    {
        Assert.Equal(expected, UsageParser.WindowLabel(window, displayName));
    }
}
