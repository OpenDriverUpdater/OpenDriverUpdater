using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Dispatching;
using OpenDriverUpdater.App.Views;

namespace OpenDriverUpdater.App;

public sealed partial class MainWindow : Window
{
    private readonly UiSettings _uiSettings = App.UiSettings;

    // Pane-resize drag state
    private bool _isResizing;
    private double _dragStartX;
    private double _dragStartLength;
    private readonly List<Snowflake> _snowflakes = [];
    private readonly Random _random = new();
    private DispatcherQueueTimer? _snowTimer;
    private DispatcherQueueTimer? _siteTimer;

    public MainWindow()
    {
        this.InitializeComponent();
        Title = $"{AppInfo.DisplayName} {AppInfo.VersionLabel}";
        ApplySiteVisuals();

        // Set Window Icon
        var hWnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hWnd);
        var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(windowId);
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "odu_favicon.ico");
        if (File.Exists(iconPath))
            appWindow.SetIcon(iconPath);

        // Restore the saved navigation pane width
        SetPaneLength(_uiSettings.NavPaneLength);
        UpdateGripVisibility();

        // Default page — selecting the item also navigates via SelectionChanged
        NavView.SelectedItem = DevicesNavItem;
        if (ContentFrame.Content is null)
            ContentFrame.Navigate(typeof(DevicesPage));

        var queue = DispatcherQueue.GetForCurrentThread();
        _snowTimer = queue.CreateTimer();
        _snowTimer.Interval = TimeSpan.FromMilliseconds(45);
        _snowTimer.Tick += (_, _) => MoveSnowflakes();
        _snowTimer.Start();

        _siteTimer = queue.CreateTimer();
        _siteTimer.Interval = TimeSpan.FromSeconds(60);
        _siteTimer.Tick += async (_, _) =>
        {
            await App.SyncSiteStateAsync();
            ApplySiteVisuals();
        };
        _siteTimer.Start();
    }

    public void ApplySiteVisuals()
    {
        var hasAnnouncement = !string.IsNullOrWhiteSpace(App.SiteAnnouncementTitle)
            || !string.IsNullOrWhiteSpace(App.SiteAnnouncementBody);
        AnnouncementTitle.Text = App.SiteAnnouncementTitle ?? string.Empty;
        AnnouncementBody.Text = App.SiteAnnouncementBody ?? string.Empty;
        AnnouncementBanner.Visibility = hasAnnouncement ? Visibility.Visible : Visibility.Collapsed;

        var snowEnabled = string.Equals(App.UiSettings.Theme, "Snow", StringComparison.OrdinalIgnoreCase);
        SnowCanvas.Visibility = snowEnabled ? Visibility.Visible : Visibility.Collapsed;
        if (snowEnabled && _snowflakes.Count == 0)
            CreateSnowflakes();
    }

    private void CreateSnowflakes()
    {
        for (var i = 0; i < 24; i++)
        {
            var flake = new TextBlock
            {
                Text = i % 3 == 0 ? "❄" : "·",
                FontSize = 10 + _random.Next(12),
                Opacity = 0.25 + (_random.NextDouble() * 0.55),
                Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(
                    Microsoft.UI.ColorHelper.FromArgb(255, 255, 255, 255))
            };
            var item = new Snowflake(flake, -_random.Next(20, 500), 0.6 + _random.NextDouble() * 1.6);
            _snowflakes.Add(item);
            SnowCanvas.Children.Add(flake);
            Canvas.SetLeft(flake, _random.Next(220, 1400));
            Canvas.SetTop(flake, item.Y);
        }
    }

    private void MoveSnowflakes()
    {
        if (SnowCanvas.Visibility != Visibility.Visible) return;
        var height = Math.Max(700, RootGrid.ActualHeight);
        foreach (var flake in _snowflakes)
        {
            flake.Y += flake.Speed;
            if (flake.Y > height + 20)
                flake.Y = -20;
            Canvas.SetTop(flake.Element, flake.Y);
        }
    }

    private sealed class Snowflake(TextBlock element, double y, double speed)
    {
        public TextBlock Element { get; } = element;
        public double Y { get; set; } = y;
        public double Speed { get; } = speed;
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.IsSettingsSelected)
        {
            ContentFrame.Navigate(typeof(SettingsPage));
            return;
        }

        if (args.SelectedItem is NavigationViewItem item && item.Tag is string tag)
        {
            var pageType = tag switch
            {
                "Devices" => typeof(DevicesPage),
                "Software" => typeof(SoftwarePage),
                "Registry" => typeof(RegistryPage),
                "Logs" => typeof(LogsPage),
                _ => typeof(DevicesPage)
            };

            ContentFrame.Navigate(pageType);
        }
    }

    // ── Resizable navigation pane ───────────────────────────────────────
    // The hamburger button still shows/hides the labels (IsPaneOpen);
    // the grip is only shown while the pane is open.

    private void NavView_PaneOpened(NavigationView sender, object args) => UpdateGripVisibility();
    private void NavView_PaneClosed(NavigationView sender, object args) => UpdateGripVisibility();

    private void UpdateGripVisibility()
    {
        PaneGrip.Visibility = NavView.IsPaneOpen ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetPaneLength(double length)
    {
        length = UiSettings.ClampPaneLength(length);
        NavView.OpenPaneLength = length;
        // Centre the 8px grip on the pane's right edge
        PaneGrip.Margin = new Thickness(length - PaneGrip.Width / 2, 0, 0, 0);
    }

    private void PaneGrip_PointerEntered(object sender, PointerRoutedEventArgs e) => PaneGripLine.Opacity = 0.8;

    private void PaneGrip_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (!_isResizing)
            PaneGripLine.Opacity = 0;
    }

    private void PaneGrip_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        _isResizing = PaneGrip.CapturePointer(e.Pointer);
        _dragStartX = e.GetCurrentPoint(RootGrid).Position.X;
        _dragStartLength = NavView.OpenPaneLength;
        e.Handled = true;
    }

    private void PaneGrip_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isResizing) return;
        var x = e.GetCurrentPoint(RootGrid).Position.X;
        SetPaneLength(_dragStartLength + (x - _dragStartX));
        e.Handled = true;
    }

    private void PaneGrip_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        PaneGrip.ReleasePointerCapture(e.Pointer);
        EndResize();
        e.Handled = true;
    }

    private void PaneGrip_PointerCaptureLost(object sender, PointerRoutedEventArgs e) => EndResize();

    // Double-click the grip to reset to the default width
    private void PaneGrip_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        SetPaneLength(UiSettings.DefaultPaneLength);
        SavePaneLength();
    }

    private void EndResize()
    {
        if (!_isResizing) return;
        _isResizing = false;
        PaneGripLine.Opacity = 0;
        SavePaneLength();
    }

    private void SavePaneLength()
    {
        if (Math.Abs(_uiSettings.NavPaneLength - NavView.OpenPaneLength) < 0.5) return;
        _uiSettings.NavPaneLength = NavView.OpenPaneLength;
        _uiSettings.Save();
    }
}
