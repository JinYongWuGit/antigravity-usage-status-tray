using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using System.Windows.Threading;
using Microsoft.Win32;

namespace AntigravityUsageTray;

/// <summary>
/// Owns the tray icon and its right-click menu. Menu choices are written straight into the
/// shared <see cref="UserSettings"/>; <see cref="SettingsChanged"/> then tells the app to save
/// and apply them.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private const int MaxTooltipLength = 127;
    private static readonly int[] IntervalPresets = [1, 5];
    private static readonly int[] OpacityPresets = [100, 90, 85, 75, 50];

    private readonly UserSettings settings;
    private readonly NotifyIcon notifyIcon;
    private readonly ToolStripMenuItem summaryItem;
    private readonly List<Action> menuSyncActions = new();
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private readonly System.Threading.Timer promotionTimer;
    private int promotionAttempts;
    private string iconText = "--";
    private string summaryText = "";
    private bool isPaused;
    private Icon? renderedIcon;
    private (string Text, bool IsPaused, Color Color) renderedAppearance;
    private bool disposed;

    public TrayIconService(UserSettings settings)
    {
        this.settings = settings;

        summaryItem = new ToolStripMenuItem("", null, (_, _) => ToggleCardRequested?.Invoke());

        var menu = new ContextMenuStrip();
        menu.Items.Add(summaryItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Show or hide card", null, (_, _) => ToggleCardRequested?.Invoke());
        menu.Items.Add("Refresh now", null, (_, _) => RefreshRequested?.Invoke());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(BuildIntervalMenu());
        menu.Items.Add(BuildTrayNumberMenu());
        menu.Items.Add(BuildToggle("Show decimal digit", () => settings.ShowDecimal, value => settings.ShowDecimal = value));
        menu.Items.Add(BuildColorMenu());
        menu.Items.Add(BuildOpacityMenu());
        menu.Items.Add(BuildToggle("Start with Windows", () => settings.StartWithWindows, value => settings.StartWithWindows = value));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitRequested?.Invoke());
        menu.Opening += (_, _) => SyncMenu();

        notifyIcon = new NotifyIcon { ContextMenuStrip = menu, Visible = true };
        notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                ToggleCardRequested?.Invoke();
            }
        };

        Update(iconText, "Antigravity usage", isPaused: false);
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        // Windows registers a new tray icon a moment after it first appears, so retry a few times.
        promotionTimer = new System.Threading.Timer(_ => TryPinToTaskbar(), null, 1000, 1500);
    }

    /// <summary>Left click on the icon, or "Show or hide card" in the menu.</summary>
    public event Action? ToggleCardRequested;

    public event Action? RefreshRequested;

    public event Action? ExitRequested;

    /// <summary>A menu choice changed <see cref="UserSettings"/>.</summary>
    public event Action? SettingsChanged;

    /// <summary>Redraws the icon and updates the tooltip. Call whenever the usage or a display setting changes.</summary>
    public void Update(string newIconText, string newSummaryText, bool isPaused)
    {
        iconText = newIconText;
        summaryText = newSummaryText;
        this.isPaused = isPaused;

        // Most refreshes leave the number unchanged; only redraw when the picture would differ.
        var appearance = (iconText, isPaused, TrayIconRenderer.ResolveTextColor(settings.TrayColor));
        if (renderedIcon is null || appearance != renderedAppearance)
        {
            var previousIcon = renderedIcon;
            renderedIcon = TrayIconRenderer.Render(iconText, isPaused, settings.TrayColor);
            renderedAppearance = appearance;
            notifyIcon.Icon = renderedIcon;
            previousIcon?.Dispose();
        }

        var tooltip = isPaused ? $"{summaryText} (paused)" : summaryText;
        notifyIcon.Text = tooltip.Length <= MaxTooltipLength ? tooltip : tooltip.Substring(0, MaxTooltipLength);
        summaryItem.Text = isPaused ? $"{summaryText} (paused - Antigravity is not running)" : summaryText;
    }

    private ToolStripMenuItem BuildIntervalMenu()
    {
        var menu = new ToolStripMenuItem("Refresh interval");
        foreach (var minutes in IntervalPresets)
        {
            menu.DropDownItems.Add(BuildChoice(
                minutes == 1 ? "1 minute" : $"{minutes} minutes",
                () => settings.RefreshIntervalMinutes == minutes,
                () => settings.RefreshIntervalMinutes = minutes));
        }

        menu.DropDownItems.Add(BuildCustomChoice(
            isCustom: () => !IntervalPresets.Contains(settings.RefreshIntervalMinutes),
            describe: () => $"{settings.RefreshIntervalMinutes} min",
            prompt: () =>
            {
                var minutes = PromptForNumber(
                    "Custom refresh interval",
                    "Refresh every (minutes):",
                    UserSettings.MinRefreshMinutes,
                    UserSettings.MaxRefreshMinutes,
                    settings.RefreshIntervalMinutes);
                if (minutes is int chosen)
                {
                    settings.RefreshIntervalMinutes = chosen;
                }

                return minutes is not null;
            }));
        return menu;
    }

    private ToolStripMenuItem BuildTrayNumberMenu()
    {
        var menu = new ToolStripMenuItem("Tray number");
        menu.DropDownItems.Add(BuildChoice("Percent used", () => !settings.ShowRemaining, () => settings.ShowRemaining = false));
        menu.DropDownItems.Add(BuildChoice("Percent left", () => settings.ShowRemaining, () => settings.ShowRemaining = true));
        return menu;
    }

    private ToolStripMenuItem BuildColorMenu()
    {
        var menu = new ToolStripMenuItem("Tray icon color");
        menu.DropDownItems.Add(BuildColorChoice("Auto (detect taskbar)", TrayIconColor.Auto));
        menu.DropDownItems.Add(BuildColorChoice("White (for dark taskbars)", TrayIconColor.White));
        menu.DropDownItems.Add(BuildColorChoice("Black (for light taskbars)", TrayIconColor.Black));
        return menu;
    }

    private ToolStripMenuItem BuildColorChoice(string text, TrayIconColor color) =>
        BuildChoice(text, () => settings.TrayColor == color, () => settings.TrayColor = color);

    private ToolStripMenuItem BuildOpacityMenu()
    {
        var menu = new ToolStripMenuItem("Card opacity");
        foreach (var percent in OpacityPresets)
        {
            menu.DropDownItems.Add(BuildChoice(
                percent == 100 ? "100% (solid)" : $"{percent}%",
                () => OpacityPercent == percent,
                () => settings.WindowOpacity = percent / 100.0));
        }

        menu.DropDownItems.Add(BuildCustomChoice(
            isCustom: () => !OpacityPresets.Contains(OpacityPercent),
            describe: () => $"{OpacityPercent}%",
            prompt: () =>
            {
                var percent = PromptForNumber(
                    "Custom card opacity",
                    "Opacity (percent):",
                    (int)(UserSettings.MinOpacity * 100),
                    100,
                    OpacityPercent);
                if (percent is int chosen)
                {
                    settings.WindowOpacity = chosen / 100.0;
                }

                return percent is not null;
            }));
        return menu;
    }

    private int OpacityPercent => (int)Math.Round(settings.WindowOpacity * 100);

    /// <summary>One option of a pick-one submenu; checked whenever <paramref name="isSelected"/> holds.</summary>
    private ToolStripMenuItem BuildChoice(string text, Func<bool> isSelected, Action select)
    {
        var item = new ToolStripMenuItem(text, null, (_, _) =>
        {
            select();
            SettingsChanged?.Invoke();
        });
        menuSyncActions.Add(() => item.Checked = isSelected());
        return item;
    }

    /// <summary>The "Custom..." option of a submenu, which shows the current value while it is in effect.</summary>
    private ToolStripMenuItem BuildCustomChoice(Func<bool> isCustom, Func<string> describe, Func<bool> prompt)
    {
        var item = new ToolStripMenuItem("Custom...", null, (_, _) =>
        {
            if (prompt())
            {
                SettingsChanged?.Invoke();
            }
        });
        menuSyncActions.Add(() =>
        {
            item.Checked = isCustom();
            item.Text = item.Checked ? $"Custom ({describe()})..." : "Custom...";
        });
        return item;
    }

    private ToolStripMenuItem BuildToggle(string text, Func<bool> isOn, Action<bool> set)
    {
        var item = new ToolStripMenuItem(text) { CheckOnClick = true };
        item.Click += (_, _) =>
        {
            set(item.Checked);
            SettingsChanged?.Invoke();
        };
        menuSyncActions.Add(() => item.Checked = isOn());
        return item;
    }

    /// <summary>Brings every check mark in line with the settings, just before the menu shows.</summary>
    private void SyncMenu()
    {
        foreach (var sync in menuSyncActions)
        {
            sync();
        }
    }

    private static int? PromptForNumber(string title, string label, int minimum, int maximum, int current)
    {
        using var form = new Form
        {
            Text = title,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterScreen,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            TopMost = true,
            ClientSize = new Size(260, 110),
        };

        var input = new NumericUpDown
        {
            Minimum = minimum,
            Maximum = maximum,
            Value = Math.Max(minimum, Math.Min(maximum, current)),
            Location = new Point(12, 40),
            Width = 100,
        };
        var okButton = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(88, 75) };
        var cancelButton = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(168, 75) };

        form.Controls.Add(new Label { Text = label, AutoSize = true, Location = new Point(12, 15) });
        form.Controls.Add(input);
        form.Controls.Add(okButton);
        form.Controls.Add(cancelButton);
        form.AcceptButton = okButton;
        form.CancelButton = cancelButton;

        return form.ShowDialog() == DialogResult.OK ? (int)input.Value : null;
    }

    /// <summary>Follows a Windows light/dark theme switch while the colour is set to Auto.</summary>
    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (settings.TrayColor != TrayIconColor.Auto ||
            e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.Color))
        {
            return;
        }

        // The event can arrive on a system thread; the icon belongs to the UI thread.
        dispatcher.BeginInvoke(new Action(Redraw));
    }

    private void Redraw()
    {
        if (!disposed)
        {
            Update(iconText, summaryText, isPaused);
        }
    }

    /// <summary>
    /// Asks Windows to keep the icon on the taskbar instead of in the overflow flyout, where a
    /// number nobody can see is no use. Best effort: this registry layout is undocumented.
    /// </summary>
    private void TryPinToTaskbar()
    {
        if (disposed || ++promotionAttempts > 5)
        {
            StopPromotionTimer();
            return;
        }

        try
        {
            var executablePath = Process.GetCurrentProcess().MainModule?.FileName;
            using var settingsKey = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings", writable: true);
            if (string.IsNullOrEmpty(executablePath) || settingsKey is null)
            {
                return;
            }

            foreach (var subKeyName in settingsKey.GetSubKeyNames())
            {
                using var subKey = settingsKey.OpenSubKey(subKeyName, writable: true);
                if (subKey?.GetValue("ExecutablePath") is string entryPath &&
                    string.Equals(entryPath, executablePath, StringComparison.OrdinalIgnoreCase))
                {
                    subKey.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                    StopPromotionTimer();
                }
            }
        }
        catch (Exception)
        {
            StopPromotionTimer();
        }
    }

    private void StopPromotionTimer()
    {
        try
        {
            promotionTimer.Change(System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
            // Disposed while a tick was running.
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        promotionTimer.Dispose();
        notifyIcon.Visible = false;
        notifyIcon.ContextMenuStrip?.Dispose();
        notifyIcon.Dispose();
        renderedIcon?.Dispose();
    }
}
