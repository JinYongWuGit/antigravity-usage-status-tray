using System.Diagnostics;
using System.IO;
using System.Text.Json;
using AntigravityUsageTray.Antigravity;

namespace AntigravityUsageTray;

/// <summary>
/// Keeps the last snapshot on disk so the tray shows real numbers the instant it starts,
/// and still has something to show while Antigravity is closed.
/// </summary>
public static class UsageCache
{
    public static string DefaultPath => Path.Combine(UserSettings.DataDirectory, "cache.json");

    public static UsageSnapshot? TryLoad(string? path = null)
    {
        try
        {
            path ??= DefaultPath;
            if (!File.Exists(path))
            {
                return null;
            }

            var snapshot = JsonSerializer.Deserialize<UsageSnapshot>(File.ReadAllText(path));

            // A cache written by a different version may lack whole sections; treat it as absent.
            return snapshot is { Groups: not null, Models: not null } &&
                   snapshot.Groups.All(group => group is { Name: not null, Buckets: not null })
                ? snapshot
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            Debug.WriteLine($"[UsageCache] Could not load cache: {ex.Message}");
            return null;
        }
    }

    public static void Save(UsageSnapshot snapshot, string? path = null)
    {
        try
        {
            path ??= DefaultPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"[UsageCache] Could not save cache: {ex.Message}");
        }
    }
}
