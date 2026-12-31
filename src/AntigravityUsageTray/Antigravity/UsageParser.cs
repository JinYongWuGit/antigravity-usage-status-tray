using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AntigravityUsageTray.Antigravity;

/// <summary>
/// Turns the JSON answers of Antigravity's local hub into a <see cref="UsageSnapshot"/>.
/// The hub serialises protobuf messages, so a field holding its default value (a 0.0 fraction,
/// a false flag) is simply absent from the JSON.
/// </summary>
public static class UsageParser
{
    private static readonly Regex VariantSuffix = new(@"\s*\([^)]*\)\s*$", RegexOptions.Compiled);

    /// <param name="userStatusJson">Body of GetUserStatus; null when that call failed.</param>
    /// <param name="quotaSummaryJson">Body of RetrieveUserQuotaSummary; null when that call failed.</param>
    /// <returns>Null when neither answer contains any quota information.</returns>
    public static UsageSnapshot? Parse(string? userStatusJson, string? quotaSummaryJson, DateTimeOffset fetchedAt)
    {
        string? plan = null;
        var models = new List<ModelQuota>();
        var modelLimits = new List<QuotaGroup>();

        using (var userStatus = TryParseJson(userStatusJson))
        {
            if (userStatus is not null && TryGet(userStatus.RootElement, out var status, "userStatus"))
            {
                plan = GetString(status, "userTier", "name") ?? GetString(status, "planStatus", "planInfo", "planName");
                ReadModels(status, models, modelLimits);
            }
        }

        var groups = new List<QuotaGroup>();
        using (var summary = TryParseJson(quotaSummaryJson))
        {
            if (summary is not null)
            {
                ReadGroups(summary.RootElement, groups);
            }
        }

        if (groups.Count == 0)
        {
            // Builds without the grouped summary only report quota per model.
            groups = modelLimits;
        }

        return groups.Count == 0 && models.Count == 0
            ? null
            : new UsageSnapshot(plan, groups, models, fetchedAt);
    }

    private static void ReadGroups(JsonElement root, List<QuotaGroup> groups)
    {
        if (!TryGet(root, out var groupArray, "response", "groups") || groupArray.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var group in groupArray.EnumerateArray())
        {
            if (!TryGet(group, out var bucketArray, "buckets") || bucketArray.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            var buckets = new List<QuotaBucket>();
            foreach (var bucket in bucketArray.EnumerateArray())
            {
                if (bucket.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var window = GetString(bucket, "window") ?? "";
                buckets.Add(new QuotaBucket(
                    WindowLabel(window, GetString(bucket, "displayName")),
                    window,
                    GetFraction(bucket, "remainingFraction"),
                    GetTime(bucket, "resetTime")));
            }

            if (buckets.Count == 0)
            {
                continue;
            }

            var members = GetString(group, "description");
            const string membersPrefix = "Models within this group:";
            if (members is not null && members.StartsWith(membersPrefix, StringComparison.OrdinalIgnoreCase))
            {
                members = members.Substring(membersPrefix.Length).Trim();
            }

            groups.Add(new QuotaGroup(GetString(group, "displayName") ?? "Models", members, buckets));
        }
    }

    /// <summary>
    /// Reads the model list, folding thinking-level variants ("Gemini X (High)", "Gemini X (Low)")
    /// into one row because they share a quota.
    /// </summary>
    private static void ReadModels(JsonElement status, List<ModelQuota> models, List<QuotaGroup> modelLimits)
    {
        if (!TryGet(status, out var configs, "cascadeModelConfigData", "clientModelConfigs") ||
            configs.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var indexByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var resetByName = new Dictionary<string, DateTimeOffset?>(StringComparer.OrdinalIgnoreCase);

        foreach (var config in configs.EnumerateArray())
        {
            var label = GetString(config, "label");
            if (string.IsNullOrWhiteSpace(label))
            {
                continue;
            }

            var name = VariantSuffix.Replace(label!, "").Trim();
            if (name.Length == 0)
            {
                name = label!.Trim();
            }

            double? remaining = null;
            DateTimeOffset? resetsAt = null;
            string? note = null;

            var disabled = TryGet(config, out var disabledFlag, "disabled") && disabledFlag.ValueKind == JsonValueKind.True;
            if (disabled)
            {
                note = GetString(config, "tagTitle") ?? "Not available";
            }
            else if (TryGet(config, out var quota, "quotaInfo"))
            {
                resetsAt = GetTime(quota, "resetTime");
                if (TryGet(quota, out _, "remainingFraction") || resetsAt is not null)
                {
                    remaining = GetFraction(quota, "remainingFraction");
                }
            }

            if (!indexByName.TryGetValue(name, out var index))
            {
                indexByName[name] = models.Count;
                resetByName[name] = resetsAt;
                models.Add(new ModelQuota(name, remaining, note));
                continue;
            }

            // Another variant of a model already listed: keep the tighter of the two.
            var existing = models[index];
            if (remaining is not null && (existing.RemainingFraction is null || remaining < existing.RemainingFraction))
            {
                models[index] = new ModelQuota(name, remaining, null);
                resetByName[name] = resetsAt;
            }
        }

        foreach (var model in models)
        {
            if (model.RemainingFraction is double fraction)
            {
                var bucket = new QuotaBucket("Limit", "", fraction, resetByName[model.Name]);
                modelLimits.Add(new QuotaGroup(model.Name, null, new[] { bucket }));
            }
        }
    }

    internal static string WindowLabel(string window, string? displayName)
    {
        switch (window.ToLowerInvariant())
        {
            case "weekly": return "Weekly limit";
            case "daily": return "Daily limit";
            case "5h": return "5-hour limit";
        }

        if (string.IsNullOrWhiteSpace(displayName))
        {
            return "Limit";
        }

        const string suffix = " Remaining";
        var label = displayName!.Trim();
        return label.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
            ? label.Substring(0, label.Length - suffix.Length)
            : label;
    }

    private static JsonDocument? TryParseJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonDocument.Parse(json!);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryGet(JsonElement element, out JsonElement value, params string[] path)
    {
        value = element;
        foreach (var name in path)
        {
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(name, out value))
            {
                return false;
            }
        }

        return true;
    }

    private static string? GetString(JsonElement element, params string[] path) =>
        TryGet(element, out var value, path) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>A fraction clamped to 0..1; an absent field is protobuf's way of writing 0.</summary>
    private static double GetFraction(JsonElement element, string name)
    {
        if (!TryGet(element, out var value, name) ||
            value.ValueKind != JsonValueKind.Number ||
            !value.TryGetDouble(out var fraction) ||
            double.IsNaN(fraction))
        {
            return 0;
        }

        return Math.Max(0, Math.Min(1, fraction));
    }

    private static DateTimeOffset? GetTime(JsonElement element, string name)
    {
        var text = GetString(element, name);
        return DateTimeOffset.TryParse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var time)
            ? time
            : null;
    }
}
