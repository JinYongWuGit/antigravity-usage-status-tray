using System.ComponentModel;
using AntigravityUsageTray.Antigravity;

namespace AntigravityUsageTray;

public enum ConnectionState
{
    /// <summary>Antigravity is running and answered the last refresh.</summary>
    Live,

    /// <summary>Antigravity is not running; the numbers shown are the last ones seen.</summary>
    Paused,

    /// <summary>Antigravity is running but the last refresh returned nothing.</summary>
    Error,
}

/// <summary>One limit of a group, ready to bind: "Weekly limit - 57% used - resets in 6d 21h".</summary>
public sealed class LimitRow
{
    public LimitRow(QuotaBucket bucket, DateTimeOffset now)
    {
        Label = bucket.Label;
        UsedText = $"{UsageFormat.Percent(bucket.UsedFraction)}% used";
        LeftText = $"{UsageFormat.Percent(bucket.RemainingFraction)}% left";
        UsedPercent = Math.Max(0, Math.Min(100, bucket.UsedFraction * 100));
        BarColor = UsageViewModel.SeverityColor(bucket.UsedFraction);

        var countdown = UsageFormat.ResetCountdown(bucket.ResetsAt, now);
        ResetText = countdown is null
            ? ""
            : bucket.ResetsAt > now
                ? $"{Capitalize(countdown)} · {UsageFormat.LocalMoment(bucket.ResetsAt.Value)}"
                : "Window has reset since the last update";
    }

    public string Label { get; }

    public string UsedText { get; }

    public string LeftText { get; }

    public double UsedPercent { get; }

    public string BarColor { get; }

    public string ResetText { get; }

    private static string Capitalize(string text) => char.ToUpperInvariant(text[0]) + text.Substring(1);
}

/// <summary>A model group with all of its limits.</summary>
public sealed class GroupRow
{
    public GroupRow(QuotaGroup group, DateTimeOffset now)
    {
        Name = group.Name;
        Members = group.Members ?? "";
        Limits = group.Buckets.Select(bucket => new LimitRow(bucket, now)).ToList();
    }

    public string Name { get; }

    public string Members { get; }

    public bool HasMembers => Members.Length > 0;

    public IReadOnlyList<LimitRow> Limits { get; }
}

/// <summary>One line of the model list: name plus either the quota left or why it is unavailable.</summary>
public sealed class ModelRow
{
    public ModelRow(ModelQuota model)
    {
        Name = model.Name;
        IsAvailable = model.Note is null;
        Status = model.Note
            ?? (model.RemainingFraction is double remaining ? $"{UsageFormat.Percent(remaining)}% left" : "No limit reported");
    }

    public string Name { get; }

    public string Status { get; }

    public bool IsAvailable { get; }
}

/// <summary>
/// Presentation state for the tray icon and the card. Every display property is derived on demand
/// from the latest snapshot and the clock, so one change notification refreshes all of them -
/// including the countdowns, which move even when the snapshot does not.
/// </summary>
public sealed class UsageViewModel : INotifyPropertyChanged
{
    private readonly Func<DateTimeOffset> clock;
    private UsageSnapshot? snapshot;
    private ConnectionState connection = ConnectionState.Paused;
    private string? error;
    private bool showRemaining;
    private bool showDecimal;
    private bool isExpanded;

    public UsageViewModel(Func<DateTimeOffset>? clock = null)
    {
        this.clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Shows a new reading from Antigravity (or the cached one at startup).</summary>
    public void Apply(UsageSnapshot newSnapshot)
    {
        snapshot = newSnapshot;
        Refresh();
    }

    /// <summary>Records whether Antigravity is reachable, without touching the numbers shown.</summary>
    public void SetConnection(bool hubRunning, string? errorMessage = null)
    {
        var hasError = hubRunning && !string.IsNullOrEmpty(errorMessage);
        connection = !hubRunning
            ? ConnectionState.Paused
            : hasError ? ConnectionState.Error : ConnectionState.Live;
        error = hasError ? errorMessage : null;
        Refresh();
    }

    /// <summary>Re-evaluates every binding; call on a timer so countdowns keep moving.</summary>
    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

    /// <summary>When true the tray shows the percentage left instead of the percentage used.</summary>
    public bool ShowRemaining
    {
        get => showRemaining;
        set
        {
            showRemaining = value;
            Refresh();
        }
    }

    /// <summary>When true the tray shows one decimal digit ("56.9").</summary>
    public bool ShowDecimal
    {
        get => showDecimal;
        set
        {
            showDecimal = value;
            Refresh();
        }
    }

    public bool IsExpanded
    {
        get => isExpanded;
        set
        {
            isExpanded = value;
            Refresh();
        }
    }

    public string ExpandArrowText => IsExpanded ? "▲" : "▼";

    public string ExpandToolTip => IsExpanded ? "Collapse" : "Expand details";

    private QuotaHeadline? Headline => snapshot?.FindHeadline();

    public bool HasData => Headline is not null;

    public bool IsPaused => connection == ConnectionState.Paused;

    /// <summary>The number drawn on the tray icon.</summary>
    public string IconText => Headline is { } headline
        ? UsageFormat.Percent(ShowRemaining ? headline.Bucket.RemainingFraction : headline.Bucket.UsedFraction, ShowDecimal)
        : "--";

    /// <summary>"57% used" or "43% left", following the tray preference.</summary>
    public string HeadlineText => Headline is { } headline
        ? ShowRemaining
            ? $"{UsageFormat.Percent(headline.Bucket.RemainingFraction)}% left"
            : $"{UsageFormat.Percent(headline.Bucket.UsedFraction)}% used"
        : "No usage data";

    /// <summary>"resets in 6d 21h" for the headline limit; empty when unknown.</summary>
    public string HeadlineResetText =>
        UsageFormat.ResetCountdown(Headline?.Bucket.ResetsAt, clock()) ?? "";

    public bool HasHeadlineReset => HeadlineResetText.Length > 0;

    /// <summary>One line for the tooltip and the menu: "Antigravity: 57% used · Gemini Models weekly limit · resets in 6d 21h".</summary>
    public string SummaryText
    {
        get
        {
            if (Headline is not { } headline)
            {
                return connection == ConnectionState.Paused
                    ? "Antigravity usage: waiting for Antigravity to start"
                    : "Antigravity usage: no data yet";
            }

            var parts = new List<string>
            {
                $"Antigravity: {HeadlineText}",
                $"{headline.Group.Name} {headline.Bucket.Label.ToLowerInvariant()}",
            };
            if (HasHeadlineReset)
            {
                parts.Add(HeadlineResetText);
            }

            return string.Join(" · ", parts);
        }
    }

    public string PlanText => snapshot?.Plan ?? "";

    public bool HasPlan => PlanText.Length > 0;

    public IReadOnlyList<GroupRow> Groups
    {
        get
        {
            var now = clock();
            return snapshot?.Groups.Select(group => new GroupRow(group, now)).ToList() ?? new List<GroupRow>();
        }
    }

    public IReadOnlyList<ModelRow> Models =>
        snapshot?.Models.Select(model => new ModelRow(model)).ToList() ?? new List<ModelRow>();

    public bool HasModels => snapshot?.Models.Count > 0;

    public string StatusText => connection switch
    {
        ConnectionState.Live => "Live",
        ConnectionState.Paused => "Paused",
        _ => "No data",
    };

    public string StatusDotColor => connection == ConnectionState.Live ? "#10B981" : "#F59E0B";

    public string StatusTextColor => connection == ConnectionState.Live ? "#34D399" : "#FBBF24";

    public string StatusToolTip => connection switch
    {
        ConnectionState.Live => "Reading usage from the running Antigravity",
        ConnectionState.Paused => "Antigravity is not running; showing the last known values",
        _ => error ?? "Antigravity returned no quota",
    };

    /// <summary>A line explaining why the numbers may be out of date; empty while live.</summary>
    public string NoticeText => connection switch
    {
        ConnectionState.Paused when HasData => "Antigravity is not running. Showing the last known values.",
        ConnectionState.Paused => "Start Antigravity and sign in to see your usage.",
        ConnectionState.Error => error ?? "Antigravity returned no quota.",
        _ => "",
    };

    public bool HasNotice => NoticeText.Length > 0;

    public string UpdatedText
    {
        get
        {
            if (snapshot is null)
            {
                return "";
            }

            var fetched = snapshot.FetchedAt.ToLocalTime();
            var today = clock().ToLocalTime().Date;
            return fetched.Date == today
                ? $"Updated {fetched:HH:mm}"
                : $"Updated {UsageFormat.LocalMoment(snapshot.FetchedAt)}";
        }
    }

    /// <summary>Green, amber or red depending on how much of a limit is used.</summary>
    public static string SeverityColor(double usedFraction) =>
        usedFraction >= 0.9 ? "#EF4444" : usedFraction >= 0.7 ? "#F59E0B" : "#10B981";
}
