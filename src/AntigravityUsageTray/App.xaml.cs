using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using AntigravityUsageTray.Antigravity;

namespace AntigravityUsageTray;

/// <summary>
/// Wires the pieces together: reads usage from Antigravity on a timer, and pushes it to the
/// tray icon, the card and the on-disk cache.
/// </summary>
public partial class App : Application
{
    /// <summary>How often to check whether Antigravity has started or stopped.</summary>
    private static readonly TimeSpan HubWatchInterval = TimeSpan.FromSeconds(2);

    /// <summary>Opening the card refreshes unless the numbers are at most this old.</summary>
    private static readonly TimeSpan FreshEnough = TimeSpan.FromSeconds(15);

    private readonly AntigravityClient client = new();
    private Mutex? singleInstanceMutex;
    private UserSettings settings = new();
    private MainWindow? card;
    private TrayIconService? tray;
    private DispatcherTimer? refreshTimer;
    private DispatcherTimer? hubWatchTimer;
    private bool isRefreshing;
    private bool hubWasRunning;
    private DateTimeOffset lastRefresh = DateTimeOffset.MinValue;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // A second copy would only add a duplicate tray icon.
        singleInstanceMutex = new Mutex(initiallyOwned: true, @"Local\AntigravityUsageTray", out var isFirstInstance);
        if (!isFirstInstance)
        {
            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;

        settings = UserSettings.Load();
        if (settings.StartWithWindows != AutoStartService.IsEnabled())
        {
            AutoStartService.SetEnabled(settings.StartWithWindows);
        }

        card = new MainWindow();
        card.RefreshRequested += () => _ = RefreshAsync();

        // Show the last known numbers immediately; the first refresh replaces them a moment later.
        if (UsageCache.TryLoad() is { } cached)
        {
            card.ViewModel.Apply(cached);
        }

        tray = new TrayIconService(settings);
        tray.ToggleCardRequested += ToggleCard;
        tray.RefreshRequested += () => _ = RefreshAsync();
        tray.ExitRequested += Shutdown;
        tray.SettingsChanged += OnSettingsChanged;

        refreshTimer = new DispatcherTimer { Interval = settings.RefreshInterval };
        refreshTimer.Tick += (_, _) => _ = RefreshAsync();
        refreshTimer.Start();

        hubWatchTimer = new DispatcherTimer { Interval = HubWatchInterval };
        hubWatchTimer.Tick += (_, _) => WatchHub();
        hubWatchTimer.Start();

        ApplySettings();
        _ = RefreshAsync();
    }

    /// <summary>Reads usage from Antigravity and shows it everywhere.</summary>
    private async Task RefreshAsync()
    {
        if (isRefreshing || card is null)
        {
            return;
        }

        isRefreshing = true;
        try
        {
            var result = await Task.Run(() => client.FetchAsync());
            lastRefresh = DateTimeOffset.UtcNow;
            hubWasRunning = result.HubRunning;

            if (result.Snapshot is { } snapshot)
            {
                card.ViewModel.Apply(snapshot);
                UsageCache.Save(snapshot);
            }

            card.ViewModel.SetConnection(result.HubRunning, result.Error);
        }
        catch (Exception ex)
        {
            // Nobody awaits a timer-driven refresh, so an escaping exception would vanish silently.
            Debug.WriteLine($"[App] Refresh failed: {ex}");
            card.ViewModel.SetConnection(hubWasRunning, $"Could not read usage: {ex.Message}");
        }
        finally
        {
            isRefreshing = false;
            UpdateTray();
        }
    }

    /// <summary>
    /// Notices Antigravity starting or stopping between refreshes, so the paused badge and the
    /// first numbers after a start do not have to wait for the next refresh tick.
    /// </summary>
    private void WatchHub()
    {
        var isRunning = HubDiscovery.FindLiveHubs().Count > 0;
        if (isRunning == hubWasRunning || isRefreshing)
        {
            return;
        }

        hubWasRunning = isRunning;
        if (isRunning)
        {
            _ = RefreshAsync();
        }
        else
        {
            card?.ViewModel.SetConnection(hubRunning: false);
            UpdateTray();
        }
    }

    private void ToggleCard()
    {
        if (card is null)
        {
            return;
        }

        if (card.IsVisible)
        {
            card.Hide();
            return;
        }

        card.ViewModel.Refresh();
        card.ShowCard();
        if (DateTimeOffset.UtcNow - lastRefresh > FreshEnough)
        {
            _ = RefreshAsync();
        }
    }

    private void OnSettingsChanged()
    {
        settings.Normalize();
        settings.Save();
        ApplySettings();
    }

    /// <summary>Pushes the current settings to everything that depends on them.</summary>
    private void ApplySettings()
    {
        if (card is null)
        {
            return;
        }

        card.CardOpacity = settings.WindowOpacity;
        card.ViewModel.ShowRemaining = settings.ShowRemaining;
        card.ViewModel.ShowDecimal = settings.ShowDecimal;

        if (refreshTimer is not null && refreshTimer.Interval != settings.RefreshInterval)
        {
            refreshTimer.Interval = settings.RefreshInterval;
        }

        if (settings.StartWithWindows != AutoStartService.IsEnabled())
        {
            AutoStartService.SetEnabled(settings.StartWithWindows);
        }

        UpdateTray();
    }

    private void UpdateTray()
    {
        if (card is null || tray is null)
        {
            return;
        }

        var viewModel = card.ViewModel;
        tray.Update(viewModel.IconText, viewModel.SummaryText, viewModel.IsPaused);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        hubWatchTimer?.Stop();
        refreshTimer?.Stop();
        tray?.Dispose();
        card?.CloseFromApplication();
        client.Dispose();
        singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Report an unexpected UI error and keep running, rather than vanish from the taskbar.
        Debug.WriteLine($"[App] Unhandled exception: {e.Exception}");
        MessageBox.Show(
            e.Exception.Message,
            "Antigravity Usage Tray",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
