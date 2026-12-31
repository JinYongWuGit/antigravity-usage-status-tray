using System.Diagnostics;
using Microsoft.Win32;

namespace AntigravityUsageTray;

/// <summary>Starts the tray at sign-in through the current user's Run registry key.</summary>
public static class AutoStartService
{
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "AntigravityUsageTray";

    public static bool IsEnabled(string keyPath = RunKeyPath, string valueName = ValueName)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyPath, writable: false);
            return !string.IsNullOrEmpty(key?.GetValue(valueName) as string);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            Debug.WriteLine($"[AutoStartService] Could not read the Run key: {ex.Message}");
            return false;
        }
    }

    public static void SetEnabled(bool enabled, string? executablePath = null, string keyPath = RunKeyPath, string valueName = ValueName)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(keyPath);
            if (key is null)
            {
                return;
            }

            if (!enabled)
            {
                key.DeleteValue(valueName, throwOnMissingValue: false);
                return;
            }

            executablePath ??= Process.GetCurrentProcess().MainModule?.FileName;
            if (!string.IsNullOrEmpty(executablePath))
            {
                key.SetValue(valueName, $"\"{executablePath}\"");
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            Debug.WriteLine($"[AutoStartService] Could not update the Run key: {ex.Message}");
        }
    }
}
