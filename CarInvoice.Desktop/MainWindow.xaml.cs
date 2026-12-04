using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;
using CarInvoice.Desktop.Services;
using CarInvoice.Desktop.ViewModels;

namespace CarInvoice.Desktop;

public partial class MainWindow : FluentWindow
{
    private bool _fittedToScreen;
    private bool _restoredPlacement;

    public MainWindow(MainWindowViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        FitToWorkingArea();
        _restoredPlacement = TryRestorePlacement();
        Closing += OnClosingSavePlacement;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Re-apply after DPI / chrome metrics are known (only when no remembered placement was used).
        if (!_restoredPlacement)
            FitToWorkingArea();
    }

    /// <summary>Last size/position, if it is still on a connected screen (monitors can change between runs).</summary>
    private bool TryRestorePlacement()
    {
        var saved = UiStateStore.Current.Window;
        if (saved is null || saved.Width < 200 || saved.Height < 150)
            return false;

        var screen = new Rect(
            SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var bounds = new Rect(saved.Left, saved.Top, saved.Width, saved.Height);
        var visible = Rect.Intersect(screen, bounds);
        // Require the top strip (title bar) to be reachable: at least 100x40 px on screen.
        if (visible.IsEmpty || visible.Width < 100 || visible.Height < 40 || saved.Top < screen.Top - 10)
            return false;

        Width = Math.Max(MinWidth, Math.Min(saved.Width, screen.Width));
        Height = Math.Max(MinHeight, Math.Min(saved.Height, screen.Height));
        Left = saved.Left;
        Top = saved.Top;
        if (saved.Maximized)
            WindowState = WindowState.Maximized;
        return true;
    }

    private void OnClosingSavePlacement(object? sender, CancelEventArgs e)
    {
        try
        {
            var normal = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
            if (normal.IsEmpty || normal.Width <= 0 || normal.Height <= 0)
                return;
            UiStateStore.Current.Window = new WindowPlacement
            {
                Left = normal.Left,
                Top = normal.Top,
                Width = normal.Width,
                Height = normal.Height,
                Maximized = WindowState == WindowState.Maximized
            };
            UiStateStore.Save();
        }
        catch (Exception ex)
        {
            CrashLog.Write("Saving window placement", ex);
        }
    }

    /// <summary>
    /// Sizes and centers the window within the current monitor's working area
    /// (excludes taskbar), clamping mins so small / high-DPI screens still fit.
    /// </summary>
    private void FitToWorkingArea()
    {
        var work = SystemParameters.WorkArea;
        if (work.Width <= 0 || work.Height <= 0) return;

        const double preferredWidth = 1280;
        const double preferredHeight = 800;
        const double margin = 0.04; // keep a small gap from screen edges

        var maxWidth = Math.Max(640, work.Width * (1 - margin));
        var maxHeight = Math.Max(480, work.Height * (1 - margin));

        MinWidth = Math.Min(800, maxWidth);
        MinHeight = Math.Min(560, maxHeight);

        Width = Math.Min(preferredWidth, maxWidth);
        Height = Math.Min(preferredHeight, maxHeight);

        // Never exceed working area even if mins were larger than the screen.
        if (Width > work.Width) Width = work.Width;
        if (Height > work.Height) Height = work.Height;

        Left = work.Left + (work.Width - Width) / 2;
        Top = work.Top + (work.Height - Height) / 2;

        if (Left < work.Left) Left = work.Left;
        if (Top < work.Top) Top = work.Top;
        if (Left + Width > work.Right) Left = Math.Max(work.Left, work.Right - Width);
        if (Top + Height > work.Bottom) Top = Math.Max(work.Top, work.Bottom - Height);

        // Maximize automatically on very small screens where preferred size barely fits.
        if (!_fittedToScreen && (work.Width < 1100 || work.Height < 700))
        {
            WindowState = WindowState.Maximized;
        }

        _fittedToScreen = true;
    }
}
