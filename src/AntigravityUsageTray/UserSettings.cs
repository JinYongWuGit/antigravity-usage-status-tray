using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AntigravityUsageTray;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TrayIconColor
{
    /// <summary>White on a dark taskbar, black on a light one.</summary>
    Auto,
    White,
    Black,
}

/// <summary>Preferences chosen from the tray menu, stored in settings.json.</summary>
public sealed class UserSettings
{
    public const int MinRefreshMinutes = 1;
    public const int MaxRefreshMinutes = 1440;
    public const double MinOpacity = 0.2;

    /// <summary>Folder for this app's settings and cache.</summary>
    public static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AntigravityUsageTray");

    public static string DefaultPath => Path.Combine(DataDirectory, "settings.json");

    public int RefreshIntervalMinutes { get; set; } = 1;

    public double WindowOpacity { get; set; } = 0.85;

    public bool StartWithWindows { get; set; } = true;

    public TrayIconColor TrayColor { get; set; } = TrayIconColor.Auto;

    /// <summary>Show the percentage left on the tray icon instead of the percentage used.</summary>
    public bool ShowRemaining { get; set; }

    public bool ShowDecimal { get; set; }

    [JsonIgnore]
    public TimeSpan RefreshInterval => TimeSpan.FromMinutes(RefreshIntervalMinutes);

    public static UserSettings Load(string? path = null)
    {
        try
        {
            path ??= DefaultPath;
            if (!File.Exists(path))
            {
                return new UserSettings();
            }

            var settings = JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(path)) ?? new UserSettings();
            settings.Normalize();
            return settings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Debug.WriteLine($"[UserSettings] Could not load settings: {ex.Message}");
            return new UserSettings();
        }
    }

    public void Save(string? path = null)
    {
        try
        {
            path ??= DefaultPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"[UserSettings] Could not save settings: {ex.Message}");
        }
    }

    /// <summary>Pulls hand-edited or outdated values back into their valid ranges.</summary>
    public void Normalize()
    {
        RefreshIntervalMinutes = Math.Max(MinRefreshMinutes, Math.Min(MaxRefreshMinutes, RefreshIntervalMinutes));
        WindowOpacity = double.IsNaN(WindowOpacity) ? 0.85 : Math.Max(MinOpacity, Math.Min(1.0, WindowOpacity));
        if (!Enum.IsDefined(typeof(TrayIconColor), TrayColor))
        {
            TrayColor = TrayIconColor.Auto;
        }
    }
}
