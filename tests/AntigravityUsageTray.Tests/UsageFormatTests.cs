namespace AntigravityUsageTray.Tests;

public class UsageFormatTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0.569148, false, "57")]
    [InlineData(0.569148, true, "56.9")]
    [InlineData(0.0, false, "0")]
    [InlineData(0.0, true, "0.0")]
    [InlineData(0.005, false, "1")]
    [InlineData(1.0, false, "100")]
    [InlineData(1.0, true, "100")]
    [InlineData(0.9996, true, "100")]
    [InlineData(1.5, false, "100")]
    [InlineData(-0.5, false, "0")]
    public void Percent_FormatsAFraction(double fraction, bool withDecimal, string expected)
    {
        Assert.Equal(expected, UsageFormat.Percent(fraction, withDecimal));
    }

    [Theory]
    [InlineData(6, 21, 37, "6d 21h")]
    [InlineData(1, 0, 0, "1d 0h")]
    [InlineData(0, 3, 12, "3h 12m")]
    [InlineData(0, 0, 45, "45m")]
    [InlineData(0, 0, 0, "under 1m")]
    public void Duration_ShowsTheTwoLargestUnits(int days, int hours, int minutes, string expected)
    {
        Assert.Equal(expected, UsageFormat.Duration(new TimeSpan(days, hours, minutes, 30)));
    }

    [Fact]
    public void ResetCountdown_CountsDownToTheReset()
    {
        Assert.Equal("resets in 6d 21h", UsageFormat.ResetCountdown(Now.AddDays(6).AddHours(21.5), Now));
    }

    [Fact]
    public void ResetCountdown_SaysWhenTheWindowIsOver()
    {
        Assert.Equal("has reset", UsageFormat.ResetCountdown(Now.AddMinutes(-1), Now));
    }

    [Fact]
    public void ResetCountdown_IsNullWithoutAResetTime()
    {
        Assert.Null(UsageFormat.ResetCountdown(null, Now));
    }

    [Fact]
    public void LocalMoment_UsesTheGivenTimeZone()
    {
        var plusOne = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(1), "test", "test");

        Assert.Equal(
            "Thu, Jan 7 at 08:31",
            UsageFormat.LocalMoment(new DateTimeOffset(2027, 1, 7, 7, 31, 13, TimeSpan.Zero), plusOne));
    }
}
