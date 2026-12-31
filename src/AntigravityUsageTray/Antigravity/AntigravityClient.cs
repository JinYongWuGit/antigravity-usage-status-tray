using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;

namespace AntigravityUsageTray.Antigravity;

/// <summary>Outcome of one attempt to read usage from Antigravity.</summary>
/// <param name="Snapshot">Fresh usage; null when nothing could be read.</param>
/// <param name="HubRunning">False when no Antigravity hub is running on this machine.</param>
/// <param name="Error">User-facing reason when a hub is running but gave no usage.</param>
public sealed record FetchResult(UsageSnapshot? Snapshot, bool HubRunning, string? Error);

/// <summary>
/// Reads the signed-in account's quota from the hub that a running Antigravity started on this
/// machine. These are the same two calls Antigravity's own quota panel makes; everything stays on
/// 127.0.0.1 and nothing is sent to any other host.
/// </summary>
public sealed class AntigravityClient : IDisposable
{
    private const string ServicePath = "exa.language_server_pb.LanguageServerService/";

    private readonly HttpClient httpClient;
    private int lastGoodProcessId;

    public AntigravityClient()
    {
        var handler = new HttpClientHandler
        {
            // Loopback traffic must never be routed through (or shown to) a system proxy.
            UseProxy = false,
            // A hub that serves HTTPS uses a self-signed certificate; accept it for loopback only.
            ServerCertificateCustomValidationCallback = (request, _, _, _) => request.RequestUri?.IsLoopback == true,
        };
        httpClient = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
    }

    public async Task<FetchResult> FetchAsync(CancellationToken cancellationToken = default)
    {
        var hubs = HubDiscovery.FindLiveHubs();
        if (hubs.Count == 0)
        {
            return new FetchResult(null, HubRunning: false, Error: null);
        }

        // Every hub reports the same account, so the first one that answers is enough.
        // Start with the hub that worked last time.
        foreach (var hub in hubs.OrderByDescending(h => h.ProcessId == lastGoodProcessId))
        {
            var snapshot = await TryFetchAsync(hub, cancellationToken).ConfigureAwait(false);
            if (snapshot is not null)
            {
                lastGoodProcessId = hub.ProcessId;
                return new FetchResult(snapshot, HubRunning: true, Error: null);
            }
        }

        return new FetchResult(
            null,
            HubRunning: true,
            Error: "Antigravity is running but returned no quota. Check that you are signed in.");
    }

    private async Task<UsageSnapshot?> TryFetchAsync(HubEndpoint hub, CancellationToken cancellationToken)
    {
        var userStatus = PostAsync(hub, "GetUserStatus", cancellationToken);
        var quotaSummary = PostAsync(hub, "RetrieveUserQuotaSummary", cancellationToken);
        await Task.WhenAll(userStatus, quotaSummary).ConfigureAwait(false);

        return UsageParser.Parse(userStatus.Result, quotaSummary.Result, DateTimeOffset.UtcNow);
    }

    /// <summary>Calls one hub method (Connect protocol, JSON); null on any failure.</summary>
    private async Task<string?> PostAsync(HubEndpoint hub, string method, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(hub.BaseAddress, ServicePath + method));
            request.Headers.TryAddWithoutValidation("Connect-Protocol-Version", "1");
            request.Headers.TryAddWithoutValidation("X-Codeium-Csrf-Token", hub.CsrfToken);
            request.Content = new StringContent("{}");
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

            using var response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                Debug.WriteLine($"[AntigravityClient] {method} on {hub} failed: {(int)response.StatusCode}");
                return null;
            }

            return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Debug.WriteLine($"[AntigravityClient] {method} on {hub} failed: {ex.Message}");
            return null;
        }
    }

    public void Dispose() => httpClient.Dispose();
}
