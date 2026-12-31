using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;

namespace AntigravityUsageTray;

/// <summary>The flyout card: a one-line summary that expands into every limit and model.</summary>
public partial class MainWindow : Window
{
    private const string PlansUrl = "https://antigravity.google/docs/plans";
    private const double ScreenMargin = 12;

    private double cardOpacity = 0.85;
    private bool allowClose;

    public MainWindow()
    {
        InitializeComponent();
        ViewModel = new UsageViewModel();
        DataContext = ViewModel;
    }

    public UsageViewModel ViewModel { get; }

    /// <summary>The user clicked "Refresh" on the card.</summary>
    public event Action? RefreshRequested;

    /// <summary>Opacity of the card while it is shown, as chosen in the tray menu.</summary>
    public double CardOpacity
    {
        get => cardOpacity;
        set
        {
            cardOpacity = Math.Max(UserSettings.MinOpacity, Math.Min(1.0, value));
            if (IsVisible)
            {
                Opacity = cardOpacity;
            }
        }
    }

    /// <summary>Shows the card in the bottom-right corner of the work area, above the tray.</summary>
    public void ShowCard()
    {
        // The size is only known after layout, so lay out invisibly, position, then reveal.
        Opacity = 0;
        Show();
        UpdateLayout();
        Left = SystemParameters.WorkArea.Right - ActualWidth - ScreenMargin;
        Top = SystemParameters.WorkArea.Bottom - ActualHeight - ScreenMargin;
        Opacity = cardOpacity;
        Activate();
    }

    /// <summary>Really closes the window; a plain Close() only hides it.</summary>
    public void CloseFromApplication()
    {
        allowClose = true;
        Close();
    }

    private void OnToggleExpand(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var right = Left + ActualWidth;
        var bottom = Top + ActualHeight;

        ViewModel.IsExpanded = !ViewModel.IsExpanded;
        UpdateLayout();

        // Keep the bottom-right corner fixed so the card grows up and to the left, away from the tray.
        Left = right - ActualWidth;
        Top = bottom - ActualHeight;
    }

    private void OnRefreshLinkClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        RefreshRequested?.Invoke();
    }

    private void OnPlansLinkClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        try
        {
            Process.Start(new ProcessStartInfo(PlansUrl) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Debug.WriteLine($"[MainWindow] Could not open {PlansUrl}: {ex.Message}");
        }
    }

    private void OnDragHandleMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        DragMove();
    }

    private void OnCloseMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Hide();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!allowClose)
        {
            e.Cancel = true;
            Hide();
        }
    }
}
