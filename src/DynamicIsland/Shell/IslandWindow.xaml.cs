using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Interop;
using System.Windows.Threading;
using DynamicIsland.Providers.Permissions;
using DynamicIsland.Settings;

namespace DynamicIsland.Shell;

public partial class IslandWindow : Window
{
    private static readonly Size CompactSize = new(230, 38);
    private static readonly Size ExpandedSize = new(400, 140);
    private static readonly Size PermissionSize = new(400, 166);
    private static readonly Duration AnimDuration = new(TimeSpan.FromMilliseconds(380));

    private readonly IslandViewModel _vm;
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _fullscreenTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _positionedForPermission;
    private nint _displayPowerNotification;
    private DispatcherOperation? _displayPlacement;
    private int _displayRecoveryTicks;

    public IslandWindow(IslandViewModel vm, AppSettings settings)
    {
        _vm = vm;
        _settings = settings;
        DataContext = vm;
        InitializeComponent();

        Pill.SizeChanged += (_, _) => { UpdateCorners(); ApplyGlass(); };
        LeftIsland.SizeChanged += (_, _) => ApplyGlass();
        RightIsland.SizeChanged += (_, _) => ApplyGlass();
        LeftIsland.IsVisibleChanged += (_, _) => ApplyGlass();
        RightIsland.IsVisibleChanged += (_, _) => ApplyGlass();
        Pill.IsVisibleChanged += (_, _) => ApplyGlass();
        vm.PropertyChanged += OnVmPropertyChanged;

        _fullscreenTimer.Tick += (_, _) => OnWatchTick();
        _fullscreenTimer.Start();

        PositionAtTop();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // Don't steal focus and stay out of Alt-Tab.
        var hwnd = new WindowInteropHelper(this).Handle;
        var style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE,
            style | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW);
        HwndSource.FromHwnd(hwnd)?.AddHook(OnWindowMessage);
        _displayPowerNotification = NativeMethods.RegisterDisplayPowerNotifications(hwnd);
        PositionAtTop();
    }

    private nint OnWindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == NativeMethods.WM_DISPLAYCHANGE ||
            (message == NativeMethods.WM_POWERBROADCAST && NativeMethods.IsDisplayWake(wParam, lParam)))
        {
            // An external display can reappear after the initial resume notification.
            _displayRecoveryTicks = 5;
            QueueDisplayPlacement();
        }
        return nint.Zero;
    }

    private void QueueDisplayPlacement()
    {
        if (_displayPlacement is not null) return;
        _displayPlacement = Dispatcher.InvokeAsync(() =>
        {
            _displayPlacement = null;
            if (!_dragging) RefreshDisplayPlacement();
        }, DispatcherPriority.Loaded);
    }

    private void RefreshDisplayPlacement()
    {
        PositionAtTop();
        Root.InvalidateVisual();
    }

    private void OnWatchTick()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == nint.Zero) return;
        if (_displayRecoveryTicks > 0 && !_dragging)
        {
            _displayRecoveryTicks--;
            RefreshDisplayPlacement();
        }
        var suppressed = NativeMethods.IsFullscreenAppActive(hwnd);
        var changed = suppressed != _vm.IsSuppressed;
        _vm.IsSuppressed = suppressed;
        if (changed) ApplyGlass();
        // Other windows (a browser opened later, another topmost app) can end up above the island.
        if (!_vm.IsSuppressed)
        {
            NativeMethods.BringToTopmost(hwnd);
            foreach (var backdrop in _backdrops) backdrop?.KeepUnder(hwnd);
        }
    }

    private const double TopWidth = 620, TopHeight = 170;
    private const double DockWidth = 420, DockHeight = 260;
    private const double VerticalWidth = 56;

    private string _appliedDock = "?"; // forces the first ApplyDock
    private CornerRadius _lastPillCorners, _lastSatelliteCorners;

    /// <summary>
    /// Flush with the top edge (notch style) or with a side edge, only the corners away from it are rounded; floating
    /// pills are rounded all round.
    /// </summary>
    private void UpdateCorners()
    {
        var dock = _settings.Dock;
        var glass = _settings.FrostedGlass;
        var r = glass ? GlassCorner : Math.Min(Math.Min(Pill.ActualHeight, dock == "" ? Pill.ActualHeight : Pill.ActualWidth) * 0.4, 28);
        var sr = glass ? GlassCorner : 15;
        var top = _settings.OffsetY > 0 ? r : 0;

        var pill = dock switch
        {
            "Left" => new CornerRadius(0, r, r, 0),
            "Right" => new CornerRadius(r, 0, 0, r),
            _ => new CornerRadius(top, top, r, r),
        };
        var satellite = dock switch
        {
            "Left" => new CornerRadius(0, sr, sr, 0),
            "Right" => new CornerRadius(sr, 0, 0, sr),
            _ => new CornerRadius(0, 0, sr, sr),
        };
        if (pill != _lastPillCorners) Pill.CornerRadius = _lastPillCorners = pill;
        if (satellite != _lastSatelliteCorners) Application.Current.Resources["SatelliteCorner"] = _lastSatelliteCorners = satellite;
    }

    /// <summary>
    /// Switches between the top layout (small islands beside the main one) and the docked layout (everything stacked
    /// along a side edge, small islands underneath).
    /// </summary>
    private void ApplyDock()
    {
        var dock = _settings.Dock is "Left" or "Right" ? _settings.Dock : "";
        if (dock == _appliedDock) return;
        _appliedDock = dock;
        _vm.IsVertical = dock != "";

        Root.ColumnDefinitions.Clear();
        Root.RowDefinitions.Clear();
        if (dock == "")
        {
            Width = TopWidth;
            Height = TopHeight;
            Root.ColumnDefinitions.Add(new ColumnDefinition());
            Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Root.ColumnDefinitions.Add(new ColumnDefinition());
            Place(LeftIsland, 0, 0, HorizontalAlignment.Right, new Thickness(0, 0, 8, 0));
            Place(Pill, 0, 1, HorizontalAlignment.Center, new Thickness(0));
            Place(RightIsland, 0, 2, HorizontalAlignment.Left, new Thickness(8, 0, 0, 0));
        }
        else
        {
            Width = DockWidth;
            Height = DockHeight;
            Root.ColumnDefinitions.Add(new ColumnDefinition());
            for (var i = 0; i < 3; i++) Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var side = dock == "Left" ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            Place(Pill, 0, 0, side, new Thickness(0));
            Place(LeftIsland, 1, 0, side, new Thickness(0, 8, 0, 0));
            Place(RightIsland, 2, 0, side, new Thickness(0, 8, 0, 0));
        }
        UpdatePillSize();
    }

    private static void Place(FrameworkElement element, int row, int column, HorizontalAlignment align, Thickness margin)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        element.HorizontalAlignment = align;
        element.Margin = margin;
    }

    /// <summary>Re-reads the configured display and dock, and puts the island where the settings say.</summary>
    public void PositionAtTop()
    {
        var monitor = Monitors.Resolve(_settings.Monitor);
        if (monitor is null) return;

        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        ApplyDock();
        // WPF's Width and Height can already reflect a transient native resize after sleep.
        var horizontal = _appliedDock == "";
        var width = (int)Math.Round((horizontal ? TopWidth : DockWidth) * monitor.Scale);
        var height = (int)Math.Round((horizontal ? TopHeight : DockHeight) * monitor.Scale);
        // Keep the visible pill (not the transparent window around it) on this display whatever the offsets say.
        var pillSize = _vm.Current is PermissionActivity ? PermissionSize : Pill.RenderSize;
        var pillWidth = (int)Math.Round(pillSize.Width * monitor.Scale);
        var pillHeight = (int)Math.Round(pillSize.Height * monitor.Scale);
        var y = monitor.Top + (int)Math.Round(_settings.OffsetY * monitor.Scale); // 0 = flush with the top edge
        y = Math.Clamp(y, monitor.Top, Math.Max(monitor.Top, monitor.Bottom - pillHeight));

        int x;
        if (horizontal)
        {
            var centerX = (monitor.Left + monitor.Right) / 2 + (int)Math.Round(_settings.OffsetX * monitor.Scale);
            centerX = Math.Clamp(centerX, monitor.Left + pillWidth / 2, Math.Max(monitor.Left + pillWidth / 2, monitor.Right - pillWidth / 2));
            x = centerX - width / 2;
        }
        else
        {
            x = _appliedDock == "Left" ? monitor.Left : monitor.Right - width;
        }
        UpdateCorners();
        NativeMethods.Place(hwnd, x, y, width, height);
        ApplyGlass();
    }

    // --- Drag to move ---------------------------------------------------------------------------------------------
    // A press only becomes a drag after the pointer has moved a few pixels, so buttons inside the card still click.

    private const double SnapThreshold = 24; // DIPs

    private bool _dragArmed, _dragging;
    private int _downX, _downY, _grabDx, _grabDy;

    private void Pill_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_vm.Current is PermissionActivity)
        {
            // A double-click must not approve a second request from the queue.
            if (e.ClickCount > 1) e.Handled = true;
            return;
        }
        if (!NativeMethods.TryGetCursorPos(out _downX, out _downY)) return;
        _dragArmed = true;
        _dragging = false;
    }

    private void Pill_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_dragArmed) return;
        if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) { EndDrag(save: _dragging); return; }
        if (!NativeMethods.TryGetCursorPos(out var x, out var y)) return;

        if (!_dragging)
        {
            var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            if (Math.Abs(x - _downX) < SystemParameters.MinimumHorizontalDragDistance * scale
                && Math.Abs(y - _downY) < SystemParameters.MinimumVerticalDragDistance * scale) return;
            _dragging = true;
            Pill.CaptureMouse();
            // Remember where on the pill it was grabbed, so it does not jump to the cursor.
            var top = Pill.PointToScreen(new Point(Pill.ActualWidth / 2, 0));
            _grabDx = _downX - (int)Math.Round(top.X);
            _grabDy = _downY - (int)Math.Round(top.Y);
        }
        DragTo(x, y);
    }

    private void Pill_PreviewMouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!_dragging) { _dragArmed = false; return; }
        e.Handled = true; // the release ends a drag; it is not a click on whatever is under the pointer
        EndDrag(save: true);
    }

    private void Pill_LostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_dragging) EndDrag(save: true);
    }

    private void EndDrag(bool save)
    {
        var wasDragging = _dragging;
        _dragArmed = _dragging = false;
        if (wasDragging) Pill.ReleaseMouseCapture();
        if (save) _settings.Save();
    }

    private const double DockRelease = 100; // DIPs: how far from the edge the pointer must get to pull a docked island off

    /// <summary>Turns a pointer position into a dock and offsets, snapping near the display's edges.</summary>
    private void DragTo(int cursorX, int cursorY)
    {
        var monitor = Monitors.All().FirstOrDefault(m => cursorX >= m.Left && cursorX < m.Right && cursorY >= m.Top && cursorY < m.Bottom)
                      ?? Monitors.Resolve(_settings.Monitor);
        if (monitor is null) return;
        var scale = monitor.Scale;
        var monitorWidth = (monitor.Right - monitor.Left) / scale;
        var monitorHeight = (monitor.Bottom - monitor.Top) / scale;
        var fromLeft = (cursorX - monitor.Left) / scale;
        var fromRight = monitorWidth - fromLeft;

        // Dock to a side edge when the pill reaches it; pull away to leave again (further out, so it does not flicker).
        var dock = _settings.SnapToEdges ? _appliedDock : "";
        if (dock == "Left" && fromLeft > DockRelease) dock = "";
        else if (dock == "Right" && fromRight > DockRelease) dock = "";
        if (dock == "" && _settings.SnapToEdges)
        {
            var centerFromLeft = fromLeft - _grabDx / scale;
            var half = Pill.ActualWidth / 2;
            if (centerFromLeft - half < SnapThreshold) dock = "Left";
            else if (monitorWidth - centerFromLeft - half < SnapThreshold) dock = "Right";
        }

        var offsetY = (cursorY - _grabDy - monitor.Top) / scale;
        var maxY = Math.Max(0, monitorHeight - Pill.ActualHeight);
        offsetY = Math.Clamp(offsetY, 0, maxY);

        if (dock == "")
        {
            var offsetX = fromLeft - _grabDx / scale - monitorWidth / 2;
            var maxX = Math.Max(0, (monitorWidth - Pill.ActualWidth) / 2);
            offsetX = Math.Clamp(offsetX, -maxX, maxX);
            if (_settings.SnapToEdges)
            {
                if (Math.Abs(offsetX) < SnapThreshold) offsetX = 0;
                else if (maxX - Math.Abs(offsetX) < SnapThreshold) offsetX = Math.Sign(offsetX) * maxX;
            }
            _settings.OffsetX = (int)Math.Round(offsetX);
        }
        if (_settings.SnapToEdges)
        {
            if (offsetY < SnapThreshold) offsetY = 0;
            else if (maxY - offsetY < SnapThreshold) offsetY = maxY;
        }

        _settings.Dock = dock;
        _settings.Monitor = monitor.IsPrimary ? "" : monitor.DeviceName;
        _settings.OffsetY = (int)Math.Round(offsetY);
        PositionAtTop();
    }

    // --- Frosted glass ---------------------------------------------------------------------------------------------

    private static readonly Brush SolidBackground = Freeze(Brushes.Black);
    // Almost invisible, but not fully: a fully transparent pixel would let clicks fall through to the backdrop.
    private static readonly Brush GlassBackground = Freeze(new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)));

    // One backdrop per pill, so the gaps between the main pill and the small islands stay clear.
    private readonly GlassBackdrop?[] _backdrops = [null, null, null];

    private static Brush Freeze(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    /// <summary>Corner radius of the glass pills. The backdrop windows get the system's own rounding, which is this size.</summary>
    private const double GlassCorner = 8;

    /// <summary>Applies the frosted-glass setting: blurred backdrop windows under the pills, and a see-through fill on them.</summary>
    private void ApplyGlass()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == nint.Zero) return;
        var on = _settings.FrostedGlass;
        Application.Current.Resources["IslandBackground"] = on ? GlassBackground : SolidBackground;

        if (on)
        {
            UpdateBackdrop(hwnd, 0, _vm.IsLeftVisible ? Outline(LeftIsland) : null);
            UpdateBackdrop(hwnd, 1, _vm.IsVisible ? Outline(Pill) : null);
            UpdateBackdrop(hwnd, 2, _vm.IsRightVisible ? Outline(RightIsland) : null);
        }
        else
        {
            CloseBackdrops();
        }
        UpdateCorners();
    }

    private void CloseBackdrops()
    {
        for (var i = 0; i < _backdrops.Length; i++)
        {
            _backdrops[i]?.Close();
            _backdrops[i] = null;
        }
    }

    private void UpdateBackdrop(nint hwnd, int index, GlassShape? shape)
    {
        var backdrop = _backdrops[index];
        if (shape is not null && backdrop is null)
        {
            backdrop = _backdrops[index] = new GlassBackdrop();
            backdrop.Show();
        }
        backdrop?.Update(hwnd, shape);
    }

    /// <summary>The area one pill covers in physical screen pixels, or null while it is hidden.</summary>
    private GlassShape? Outline(FrameworkElement element)
    {
        if (!element.IsVisible || element.ActualWidth < 1 || element.ActualHeight < 1 ||
            PresentationSource.FromVisual(element) is null) return null;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var origin = element.PointToScreen(new Point(0, 0));
        var left = (int)Math.Round(origin.X);
        var top = (int)Math.Round(origin.Y);
        var right = left + (int)Math.Round(element.ActualWidth * scale) - 1;
        var bottom = top + (int)Math.Round(element.ActualHeight * scale) - 1;
        // Push the rounded corners of any edge the pill is flush with out of the screen, so that edge stays flat.
        var overscan = (int)Math.Ceiling(GlassCorner * scale) + 2;
        var onTop = _settings.OffsetY <= 0 && (_appliedDock == "" || element == Pill);
        return new GlassShape(left, top, right, bottom, onTop ? overscan : 0,
            _appliedDock == "Left" ? overscan : 0, _appliedDock == "Right" ? overscan : 0);
    }

    protected override void OnClosed(EventArgs e)
    {
        _fullscreenTimer.Stop();
        _displayPlacement?.Abort();
        if (_displayPowerNotification != nint.Zero)
            NativeMethods.UnregisterPowerSettingNotification(_displayPowerNotification);
        _vm.PropertyChanged -= OnVmPropertyChanged;
        CloseBackdrops();
        base.OnClosed(e);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        QueueDisplayPlacement();
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IslandViewModel.Current))
        {
            if (_vm.Current is PermissionActivity)
            {
                _positionedForPermission = true;
                PositionAtTop();
            }
            if (_positionedForPermission) UpdatePillSize();
        }
        if (e.PropertyName is nameof(IslandViewModel.IsExpanded) or nameof(IslandViewModel.IsVertical))
            UpdatePillSize();
    }

    /// <summary>
    /// Animates the pill to its size. Docked and collapsed, the width is fixed and the height follows the stacked
    /// content; otherwise it is the usual compact or expanded size.
    /// </summary>
    private void UpdatePillSize()
    {
        if (!IsLoaded && !IsInitialized) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        void Animate(DependencyProperty property, double from, double to)
        {
            var animation = new DoubleAnimation(double.IsNaN(from) || from <= 0 ? to : from, to, AnimDuration) { EasingFunction = ease };
            if (property == WidthProperty && _positionedForPermission && _vm.Current is not PermissionActivity)
                animation.Completed += (_, _) => Dispatcher.InvokeAsync(() =>
                {
                    if (_vm.Current is PermissionActivity) return;
                    _positionedForPermission = false;
                    PositionAtTop();
                }, DispatcherPriority.Loaded);
            Pill.BeginAnimation(property, animation);
        }

        var isPermission = _vm.Current is PermissionActivity;
        if (_vm.IsVertical && !_vm.IsExpanded && !isPermission)
        {
            Animate(WidthProperty, Pill.ActualWidth, VerticalWidth);
            Pill.BeginAnimation(HeightProperty, null);
            Pill.Height = double.NaN;
            return;
        }
        var target = isPermission ? PermissionSize : _vm.IsExpanded ? ExpandedSize : CompactSize;
        Animate(WidthProperty, Pill.ActualWidth, target.Width);
        Animate(HeightProperty, Pill.ActualHeight, target.Height);
    }

    private void Pill_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e) => _vm.PointerEntered();
    private void Pill_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e) => _vm.PointerLeft();
}
