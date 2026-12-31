using System.Text.Json.Serialization;

namespace AntigravityUsageTray.Antigravity;

/// <summary>One limit window (weekly, 5-hour, ...) of a model group.</summary>
/// <param name="Label">Display name of the window, e.g. "Weekly limit".</param>
/// <param name="Window">Raw window id from Antigravity, e.g. "weekly" or "5h".</param>
/// <param name="RemainingFraction">Share of the limit still available, 0..1.</param>
public sealed record QuotaBucket(string Label, string Window, double RemainingFraction, DateTimeOffset? ResetsAt)
{
    [JsonIgnore]
    public double UsedFraction => 1 - RemainingFraction;
}

/// <summary>A set of models that draw from the same limits, as shown in Antigravity's own quota panel.</summary>
public sealed record QuotaGroup(string Name, string? Members, IReadOnlyList<QuotaBucket> Buckets);

/// <summary>Availability of one model family for the signed-in account.</summary>
/// <param name="RemainingFraction">Null when Antigravity reports no quota for the model.</param>
/// <param name="Note">Why the model is unavailable, e.g. "Pay-as-you-go"; null when it is usable.</param>
public sealed record ModelQuota(string Name, double? RemainingFraction, string? Note);

/// <summary>The limit closest to running out, with the group it belongs to.</summary>
public sealed record QuotaHeadline(QuotaGroup Group, QuotaBucket Bucket);

/// <summary>Everything the tray shows, as read from Antigravity at <see cref="FetchedAt"/>.</summary>
public sealed record UsageSnapshot(
    string? Plan,
    IReadOnlyList<QuotaGroup> Groups,
    IReadOnlyList<ModelQuota> Models,
    DateTimeOffset FetchedAt)
{
    /// <summary>The bucket with the least quota left: the one the user will hit first.</summary>
    public QuotaHeadline? FindHeadline()
    {
        QuotaHeadline? headline = null;
        foreach (var group in Groups)
        {
            foreach (var bucket in group.Buckets)
            {
                if (headline is null || bucket.RemainingFraction < headline.Bucket.RemainingFraction)
                {
                    headline = new QuotaHeadline(group, bucket);
                }
            }
        }

        return headline;
    }
}
