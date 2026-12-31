using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace AntigravityUsageTray.Antigravity;

/// <summary>Where a running Antigravity hub listens, and the token it expects on every request.</summary>
public sealed class HubEndpoint
{
    public HubEndpoint(int processId, Uri baseAddress, string csrfToken)
    {
        ProcessId = processId;
        BaseAddress = baseAddress;
        CsrfToken = csrfToken;
    }

    public int ProcessId { get; }

    public Uri BaseAddress { get; }

    /// <summary>Per-launch secret. Only ever sent to <see cref="BaseAddress"/>; never logged or stored.</summary>
    public string CsrfToken { get; }

    public override string ToString() => $"hub pid {ProcessId} at {BaseAddress}";
}

/// <summary>
/// Finds running Antigravity hubs. Each Antigravity window starts a local hub (agy.exe) and
/// describes it in <c>~/.gemini/antigravity*/daemon/*.json</c>: process id, loopback port and
/// CSRF token. Reading that file is all it takes to talk to the hub - no login, no API key.
/// </summary>
public static class HubDiscovery
{
    private static readonly string[] HubProcessNameParts = ["agy", "language_server", "antigravity"];

    public static string GeminiHome => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".gemini");

    /// <summary>Hubs whose process is still alive, most recently started first.</summary>
    public static IReadOnlyList<HubEndpoint> FindLiveHubs() => FindLiveHubs(GeminiHome, IsHubProcessAlive);

    internal static IReadOnlyList<HubEndpoint> FindLiveHubs(string geminiHome, Func<int, bool> isAlive)
    {
        var hubs = new List<HubEndpoint>();
        try
        {
            if (!Directory.Exists(geminiHome))
            {
                return hubs;
            }

            var descriptors = Directory.EnumerateDirectories(geminiHome, "antigravity*")
                .Select(appDir => Path.Combine(appDir, "daemon"))
                .Where(Directory.Exists)
                .SelectMany(daemonDir => Directory.EnumerateFiles(daemonDir, "*.json"))
                .OrderByDescending(File.GetLastWriteTimeUtc);

            foreach (var file in descriptors)
            {
                var hub = TryReadDescriptor(file);
                if (hub is not null && isAlive(hub.ProcessId))
                {
                    hubs.Add(hub);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"[HubDiscovery] Could not scan {geminiHome}: {ex.Message}");
        }

        return hubs;
    }

    private static HubEndpoint? TryReadDescriptor(string file)
    {
        try
        {
            return ParseDescriptor(File.ReadAllText(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The hub rewrites or removes its descriptor as it starts and stops.
            return null;
        }
    }

    /// <summary>Parses a hub descriptor; null when it is malformed or names no usable port.</summary>
    internal static HubEndpoint? ParseDescriptor(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var pid = GetInt(root, "pid");
            var token = root.TryGetProperty("csrfToken", out var tokenValue) && tokenValue.ValueKind == JsonValueKind.String
                ? tokenValue.GetString()
                : null;
            if (pid <= 0 || string.IsNullOrEmpty(token))
            {
                return null;
            }

            var httpPort = GetInt(root, "httpPort");
            var httpsPort = GetInt(root, "httpsPort");
            if (IsPort(httpPort))
            {
                return new HubEndpoint(pid, new Uri($"http://127.0.0.1:{httpPort}/"), token!);
            }

            return IsPort(httpsPort)
                ? new HubEndpoint(pid, new Uri($"https://127.0.0.1:{httpsPort}/"), token!)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static int GetInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : 0;

    private static bool IsPort(int port) => port is > 0 and <= 65535;

    /// <summary>
    /// True when the process still runs and looks like an Antigravity hub. The name check guards
    /// against a stale descriptor whose process id Windows has since handed to something else.
    /// </summary>
    /// <remarks>
    /// This runs every couple of seconds for as long as the tray is up, so it asks Windows about
    /// the one process directly. <see cref="Process.ProcessName"/> would snapshot every process
    /// on the machine for each call.
    /// </remarks>
    internal static bool IsHubProcessAlive(int processId)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            if (!GetExitCodeProcess(handle, out var exitCode) || exitCode != StillActive)
            {
                return false;
            }

            var path = new StringBuilder(1024);
            var length = path.Capacity;
            if (!QueryFullProcessImageName(handle, 0, path, ref length))
            {
                return false;
            }

            return LooksLikeHub(Path.GetFileNameWithoutExtension(path.ToString()));
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    internal static bool LooksLikeHub(string processName) =>
        HubProcessNameParts.Any(part => processName.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0);

    private const int ProcessQueryLimitedInformation = 0x1000;
    private const int StillActive = 259;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(int desiredAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(IntPtr process, out int exitCode);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder exeName, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
