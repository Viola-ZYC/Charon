using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Charon.App.Services;
using Charon.Core.Models;
using Charon.Core.Services;

namespace Charon.App.Views;

public partial class FloatingOrbWindow : Window
{
    public const int LogicalSizeDip = 56;

    private static readonly IEasingFunction EaseOut = new CubicEase { EasingMode = EasingMode.EaseOut };
    private static readonly IEasingFunction EaseIn = new CubicEase { EasingMode = EasingMode.EaseIn };

    private readonly DispatcherTimer _tuckTimer;
    private IntPtr _hwnd;
    private UIElement? _capturedElement;
    private bool _isPointerDown;
    private bool _isDraggingOrb;
    private bool _isContextMenuOpen;
    private bool _isLineMode;
    private int _transitionVersion;
    private int _morphVersion;

    private DockEdge _dockEdge = DockEdge.None;
    private ScreenRect _orbRect;

    private NativeMethods.POINT _pressScreenPoint;
    private ScreenRect _pressWindowRect;

    public event Action? OpenRequested;
    public event Action? DragRevealRequested;
    public event Action<IDataObject>? DirectDropReceived;
    public event Action<OrbDockState>? OrbStateChanged;
    public event Action? NewTextRequested;
    public event Action? OpenCacheRequested;
    public event Action? OpenSettingsRequested;
    public event Action? ExitRequested;

    public FloatingOrbWindow()
    {
        InitializeComponent();

        _tuckTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(420) };
        _tuckTimer.Tick += OnTuckTimerTick;

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.SetToolWindowStyle(_hwnd, noActivate: true);
        };

        PreviewDragEnter += (_, e) =>
        {
            _tuckTimer.Stop();
            SetVisualState(hovered: true, dragActive: true);
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
            DragRevealRequested?.Invoke();
        };

        PreviewDragOver += (_, e) =>
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        };

        PreviewDragLeave += (_, _) =>
        {
            SetVisualState(hovered: false, dragActive: false);
            ScheduleLineMorphIfDocked();
        };

        PreviewDrop += (_, e) =>
        {
            SetVisualState(hovered: false, dragActive: false);
            e.Handled = true;
            DirectDropReceived?.Invoke(e.Data);
        };
    }

    public void PositionAndShow(OrbDockState state, bool animateEnter = true, bool tuckAfterDelay = true)
    {
        _tuckTimer.Stop();
        _transitionVersion++;
        _morphVersion++;

        _dockEdge = state.Edge;
        _orbRect = state.ExpandedRect;

        ConfigureGeometryForEdge(_dockEdge);
        ApplyStateImmediate(asLine: false);
        SetVisualState(hovered: false, dragActive: false);

        if (!IsVisible)
            Show();

        if (_hwnd == IntPtr.Zero)
            _hwnd = new WindowInteropHelper(this).Handle;

        NativeMethods.SetWindowBoundsPhysical(_hwnd, _orbRect, activate: false);

        if (animateEnter)
        {
            PlayEnterAnimation();
        }
        else
        {
            ResetRootTransformImmediate();
        }

        if (_dockEdge != DockEdge.None)
        {
            if (tuckAfterDelay)
                ScheduleLineMorphIfDocked(delayMs: 560);
            else
                MorphToLine(animate: false);
        }
    }

    public async Task HideOrbAnimatedAsync()
    {
        _tuckTimer.Stop();
        _isPointerDown = false;
        _isDraggingOrb = false;
        ReleaseCapturedElement();

        if (!IsVisible)
            return;

        int ver = ++_transitionVersion;
        var dur = TimeSpan.FromMilliseconds(110);

        RootHost.BeginAnimation(OpacityProperty, new DoubleAnimation(RootHost.Opacity, 0.0, dur) { EasingFunction = EaseIn });
        RootScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(RootScale.ScaleX, 0.78, dur) { EasingFunction = EaseIn });
        RootScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(RootScale.ScaleY, 0.78, dur) { EasingFunction = EaseIn });

        await Task.Delay(115);
        if (ver == _transitionVersion && IsVisible)
        {
            Hide();
            ResetRootTransformImmediate();
        }
    }

    public void HideOrbImmediate()
    {
        _tuckTimer.Stop();
        _transitionVersion++;
        _morphVersion++;
        _isPointerDown = false;
        _isDraggingOrb = false;
        ReleaseCapturedElement();

        SetVisualState(hovered: false, dragActive: false);
        if (IsVisible)
            Hide();
        ResetRootTransformImmediate();
    }

    public int GetPhysicalSizePx()
    {
        double dpi = _hwnd != IntPtr.Zero ? NativeMethods.GetDpiScale(_hwnd) : 1.0;
        return Math.Max(44, (int)Math.Round(LogicalSizeDip * dpi));
    }

    public double GetCurrentDpiScale() =>
        _hwnd != IntPtr.Zero ? NativeMethods.GetDpiScale(_hwnd) : 1.0;

    private void PlayEnterAnimation()
    {
        var dur = TimeSpan.FromMilliseconds(165);
        RootHost.Opacity = 0;
        RootScale.ScaleX = 0.74;
        RootScale.ScaleY = 0.74;

        RootHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = EaseOut });
        RootScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.74, 1.0, dur) { EasingFunction = EaseOut });
        RootScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.74, 1.0, dur) { EasingFunction = EaseOut });
    }

    private void ResetRootTransformImmediate()
    {
        RootHost.BeginAnimation(OpacityProperty, null);
        RootScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        RootScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        RootHost.Opacity = 1.0;
        RootScale.ScaleX = 1.0;
        RootScale.ScaleY = 1.0;
    }

    private void OnHitAreaMouseEnter(object sender, MouseEventArgs e)
    {
        _tuckTimer.Stop();
        if (!_isDraggingOrb)
            SetVisualState(hovered: true, dragActive: false);

        if (_isLineMode && _dockEdge != DockEdge.None && !_isDraggingOrb)
            MorphToOrb(animate: true);
    }

    private void OnHitAreaMouseLeave(object sender, MouseEventArgs e)
    {
        if (_isDraggingOrb || _isContextMenuOpen)
            return;

        if (IsCursorInsideOrbWindow(padPx: 2))
            return;

        SetVisualState(hovered: false, dragActive: false);
        ScheduleLineMorphIfDocked();
    }

    private void OnOrbMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
            return;

        _tuckTimer.Stop();

        if (_hwnd == IntPtr.Zero)
            _hwnd = new WindowInteropHelper(this).Handle;

        if (!NativeMethods.GetCursorPos(out _pressScreenPoint) ||
            !NativeMethods.GetWindowRect(_hwnd, out var rawRect))
        {
            return;
        }

        _pressWindowRect = rawRect.ToScreenRect();
        _isPointerDown = true;
        _isDraggingOrb = false;
        _capturedElement = sender as UIElement;
        _capturedElement?.CaptureMouse();
        e.Handled = true;
    }

    private void OnOrbMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isPointerDown || e.LeftButton != MouseButtonState.Pressed)
            return;

        if (!NativeMethods.GetCursorPos(out var cur))
            return;

        int dx = cur.X - _pressScreenPoint.X;
        int dy = cur.Y - _pressScreenPoint.Y;

        if (!_isDraggingOrb && (Math.Abs(dx) >= 5 || Math.Abs(dy) >= 5))
        {
            _isDraggingOrb = true;
            if (_isLineMode)
                MorphToOrb(animate: false);
            ConfigureGeometryForEdge(DockEdge.None);
            SetVisualState(hovered: true, dragActive: false);
        }

        if (_isDraggingOrb)
        {
            var moved = ScreenRect.FromXyWh(
                _pressWindowRect.Left + dx,
                _pressWindowRect.Top + dy,
                _pressWindowRect.Width,
                _pressWindowRect.Height);
            NativeMethods.SetWindowBoundsPhysical(_hwnd, moved, activate: false);
        }
    }

    private void ReleaseCapturedElement()
    {
        if (_capturedElement is { IsMouseCaptured: true })
            _capturedElement.ReleaseMouseCapture();
        _capturedElement = null;
    }

    private void OnOrbMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPointerDown)
            return;

        _isPointerDown = false;
        ReleaseCapturedElement();

        bool wasDrag = _isDraggingOrb;
        _isDraggingOrb = false;
        e.Handled = true;

        if (wasDrag)
        {
            if (NativeMethods.GetWindowRect(_hwnd, out var rawRect))
            {
                var monitors = NativeMethods.GetAllMonitors();
                double dpi = GetCurrentDpiScale();
                int snapThreshold = Math.Max(20, (int)Math.Round(28 * dpi));
                int visiblePeek = Math.Max(16, (int)Math.Round(22 * dpi));

                var dockState = EdgeDockCalculator.EvaluateOrbDock(
                    rawRect.ToScreenRect(),
                    monitors,
                    snapThreshold,
                    visiblePeek,
                    dockedMarginPx: 0);

                _dockEdge = dockState.Edge;
                _orbRect = dockState.ExpandedRect;

                ConfigureGeometryForEdge(_dockEdge);
                NativeMethods.SetWindowBoundsPhysical(_hwnd, _orbRect, activate: false);
                OrbStateChanged?.Invoke(dockState);

                if (_dockEdge != DockEdge.None)
                    ScheduleLineMorphIfDocked(delayMs: 420);
            }
        }
        else
        {
            OpenRequested?.Invoke();
        }
    }

    private void ScheduleLineMorphIfDocked(int delayMs = 420)
    {
        if (_dockEdge == DockEdge.None || _isDraggingOrb || _isContextMenuOpen || !IsVisible)
            return;

        _tuckTimer.Interval = TimeSpan.FromMilliseconds(delayMs);
        _tuckTimer.Stop();
        _tuckTimer.Start();
    }

    private void OnTuckTimerTick(object? sender, EventArgs e)
    {
        _tuckTimer.Stop();
        if (_dockEdge == DockEdge.None || _isDraggingOrb || _isContextMenuOpen || !IsVisible || _isLineMode)
            return;

        if (IsCursorInsideOrbWindow(padPx: 4))
        {
            ScheduleLineMorphIfDocked(delayMs: 320);
            return;
        }

        MorphToLine(animate: true);
    }

    private void ConfigureGeometryForEdge(DockEdge edge)
    {
        switch (edge)
        {
            case DockEdge.Right:
                OrbBody.HorizontalAlignment = HorizontalAlignment.Right;
                OrbBody.VerticalAlignment = VerticalAlignment.Center;
                OrbBody.Margin = new Thickness(0, 0, 3, 0);

                EdgeBlade.HorizontalAlignment = HorizontalAlignment.Right;
                EdgeBlade.VerticalAlignment = VerticalAlignment.Center;
                EdgeBlade.Width = 7;
                EdgeBlade.Height = 48;
                EdgeBlade.CornerRadius = new CornerRadius(4, 0, 0, 4);
                EdgeBlade.BorderThickness = new Thickness(1, 1, 0, 1);
                EdgeFilament.Width = 1.5;
                EdgeFilament.Height = 24;
                EdgeFilament.Background = (Brush)FindResource("VerticalGoldFilamentBrush");

                EdgeHitStrip.HorizontalAlignment = HorizontalAlignment.Right;
                EdgeHitStrip.VerticalAlignment = VerticalAlignment.Stretch;
                EdgeHitStrip.Width = 14;
                EdgeHitStrip.Height = double.NaN;
                break;

            case DockEdge.Left:
                OrbBody.HorizontalAlignment = HorizontalAlignment.Left;
                OrbBody.VerticalAlignment = VerticalAlignment.Center;
                OrbBody.Margin = new Thickness(3, 0, 0, 0);

                EdgeBlade.HorizontalAlignment = HorizontalAlignment.Left;
                EdgeBlade.VerticalAlignment = VerticalAlignment.Center;
                EdgeBlade.Width = 7;
                EdgeBlade.Height = 48;
                EdgeBlade.CornerRadius = new CornerRadius(0, 4, 4, 0);
                EdgeBlade.BorderThickness = new Thickness(0, 1, 1, 1);
                EdgeFilament.Width = 1.5;
                EdgeFilament.Height = 24;
                EdgeFilament.Background = (Brush)FindResource("VerticalGoldFilamentBrush");

                EdgeHitStrip.HorizontalAlignment = HorizontalAlignment.Left;
                EdgeHitStrip.VerticalAlignment = VerticalAlignment.Stretch;
                EdgeHitStrip.Width = 14;
                EdgeHitStrip.Height = double.NaN;
                break;

            case DockEdge.Top:
                OrbBody.HorizontalAlignment = HorizontalAlignment.Center;
                OrbBody.VerticalAlignment = VerticalAlignment.Top;
                OrbBody.Margin = new Thickness(0, 3, 0, 0);

                EdgeBlade.HorizontalAlignment = HorizontalAlignment.Center;
                EdgeBlade.VerticalAlignment = VerticalAlignment.Top;
                EdgeBlade.Width = 48;
                EdgeBlade.Height = 7;
                EdgeBlade.CornerRadius = new CornerRadius(0, 0, 4, 4);
                EdgeBlade.BorderThickness = new Thickness(1, 0, 1, 1);
                EdgeFilament.Width = 24;
                EdgeFilament.Height = 1.5;
                EdgeFilament.Background = (Brush)FindResource("HorizontalGoldFilamentBrush");

                EdgeHitStrip.HorizontalAlignment = HorizontalAlignment.Stretch;
                EdgeHitStrip.VerticalAlignment = VerticalAlignment.Top;
                EdgeHitStrip.Width = double.NaN;
                EdgeHitStrip.Height = 14;
                break;

            default:
                OrbBody.HorizontalAlignment = HorizontalAlignment.Center;
                OrbBody.VerticalAlignment = VerticalAlignment.Center;
                OrbBody.Margin = new Thickness(0);
                EdgeHitStrip.Visibility = Visibility.Collapsed;
                EdgeBlade.Visibility = Visibility.Collapsed;
                break;
        }
    }

    private (double OffsetX, double OffsetY, double ScaleX, double ScaleY) GetEdgeRetractVectors() => _dockEdge switch
    {
        DockEdge.Right => (18, 0, 0.35, 0.86),
        DockEdge.Left => (-18, 0, 0.35, 0.86),
        DockEdge.Top => (0, -18, 0.86, 0.35),
        _ => (0, 0, 1.0, 1.0)
    };

    private async void MorphToLine(bool animate)
    {
        if (_dockEdge == DockEdge.None)
            return;

        int ver = ++_morphVersion;
        _isLineMode = true;
        EdgeHitStrip.Visibility = Visibility.Visible;
        EdgeBlade.Visibility = Visibility.Visible;

        if (!animate)
        {
            ApplyStateImmediate(asLine: true);
            return;
        }

        var (ox, oy, sx, sy) = GetEdgeRetractVectors();
        var orbDur = TimeSpan.FromMilliseconds(145);
        var bladeDur = TimeSpan.FromMilliseconds(175);

        OrbBody.BeginAnimation(OpacityProperty, new DoubleAnimation(OrbBody.Opacity, 0.0, orbDur) { EasingFunction = EaseIn });
        OrbScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(OrbScale.ScaleX, sx, orbDur) { EasingFunction = EaseIn });
        OrbScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(OrbScale.ScaleY, sy, orbDur) { EasingFunction = EaseIn });
        OrbTranslate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(OrbTranslate.X, ox, orbDur) { EasingFunction = EaseIn });
        OrbTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(OrbTranslate.Y, oy, orbDur) { EasingFunction = EaseIn });

        BladeScale.ScaleX = _dockEdge == DockEdge.Top ? 0.72 : 1.0;
        BladeScale.ScaleY = _dockEdge == DockEdge.Top ? 1.0 : 0.72;
        EdgeBlade.BeginAnimation(OpacityProperty, new DoubleAnimation(EdgeBlade.Opacity, 0.96, bladeDur) { EasingFunction = EaseOut });
        BladeScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(BladeScale.ScaleX, 1.0, bladeDur) { EasingFunction = EaseOut });
        BladeScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(BladeScale.ScaleY, 1.0, bladeDur) { EasingFunction = EaseOut });

        await Task.Delay(150);
        if (ver == _morphVersion && _isLineMode)
        {
            OrbBody.Visibility = Visibility.Collapsed;
        }
    }

    private async void MorphToOrb(bool animate)
    {
        int ver = ++_morphVersion;
        _isLineMode = false;
        OrbBody.Visibility = Visibility.Visible;

        SetVisualState(hovered: IsCursorInsideOrbWindow(padPx: 2), dragActive: false);

        if (!animate)
        {
            ApplyStateImmediate(asLine: false);
            return;
        }

        var (ox, oy, sx, sy) = GetEdgeRetractVectors();
        var bladeDur = TimeSpan.FromMilliseconds(105);
        var orbDur = TimeSpan.FromMilliseconds(175);

        EdgeBlade.BeginAnimation(OpacityProperty, new DoubleAnimation(EdgeBlade.Opacity, 0.0, bladeDur) { EasingFunction = EaseIn });

        OrbBody.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, orbDur) { EasingFunction = EaseOut });
        OrbScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(sx, 1.0, orbDur) { EasingFunction = EaseOut });
        OrbScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(sy, 1.0, orbDur) { EasingFunction = EaseOut });
        OrbTranslate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(ox, 0.0, orbDur) { EasingFunction = EaseOut });
        OrbTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(oy, 0.0, orbDur) { EasingFunction = EaseOut });

        await Task.Delay(115);
        if (ver == _morphVersion && !_isLineMode)
        {
            EdgeBlade.Visibility = Visibility.Collapsed;
            EdgeHitStrip.Visibility = Visibility.Collapsed;
        }
    }

    private void ApplyStateImmediate(bool asLine)
    {
        _isLineMode = asLine;
        OrbBody.BeginAnimation(OpacityProperty, null);
        OrbScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        OrbScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        OrbTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        OrbTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        EdgeBlade.BeginAnimation(OpacityProperty, null);
        BladeScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        BladeScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);

        if (asLine && _dockEdge != DockEdge.None)
        {
            OrbBody.Visibility = Visibility.Collapsed;
            OrbBody.Opacity = 0;
            EdgeBlade.Visibility = Visibility.Visible;
            EdgeBlade.Opacity = 0.96;
            BladeScale.ScaleX = 1.0;
            BladeScale.ScaleY = 1.0;
            EdgeHitStrip.Visibility = Visibility.Visible;
        }
        else
        {
            OrbBody.Visibility = Visibility.Visible;
            OrbBody.Opacity = 1.0;
            OrbScale.ScaleX = 1.0;
            OrbScale.ScaleY = 1.0;
            OrbTranslate.X = 0;
            OrbTranslate.Y = 0;
            EdgeBlade.Visibility = Visibility.Collapsed;
            EdgeBlade.Opacity = 0;
            EdgeHitStrip.Visibility = Visibility.Collapsed;
        }
    }

    private bool IsCursorInsideOrbWindow(int padPx)
    {
        if (_hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(_hwnd, out var rect) || !NativeMethods.GetCursorPos(out var pt))
            return false;

        return pt.X >= rect.Left - padPx && pt.X <= rect.Right + padPx &&
               pt.Y >= rect.Top - padPx && pt.Y <= rect.Bottom + padPx;
    }

    private void SetVisualState(bool hovered, bool dragActive)
    {
        if (dragActive)
        {
            OrbBody.Background = (Brush)FindResource("OrbCoreDragBrush");
            OrbBody.BorderBrush = (Brush)FindResource("BrushedGoldBrightBrush");
            OrbBody.BorderThickness = new Thickness(2.0);
            EdgeBlade.BorderBrush = (Brush)FindResource("BrushedGoldBrightBrush");
        }
        else if (hovered)
        {
            OrbBody.Background = (Brush)FindResource("OrbCoreHoverBrush");
            OrbBody.BorderBrush = (Brush)FindResource("BrushedGoldBrightBrush");
            OrbBody.BorderThickness = new Thickness(1.85);
            EdgeBlade.BorderBrush = (Brush)FindResource("BrushedGoldBrightBrush");
        }
        else
        {
            OrbBody.Background = (Brush)FindResource("OrbCoreBrush");
            OrbBody.BorderBrush = (Brush)FindResource("BrushedGoldBrush");
            OrbBody.BorderThickness = new Thickness(1.75);
            EdgeBlade.BorderBrush = new SolidColorBrush(Color.FromArgb(0x99, 0xD4, 0xB4, 0x6A));
        }
    }

    private void OnContextMenuOpened(object sender, RoutedEventArgs e)
    {
        _isContextMenuOpen = true;
        _tuckTimer.Stop();
        if (_isLineMode)
            MorphToOrb(animate: true);
    }

    private void OnContextMenuClosed(object sender, RoutedEventArgs e)
    {
        _isContextMenuOpen = false;
        ScheduleLineMorphIfDocked(delayMs: 420);
    }

    private void OnContextOpenClick(object sender, RoutedEventArgs e) => OpenRequested?.Invoke();
    private void OnContextNewTextClick(object sender, RoutedEventArgs e) => NewTextRequested?.Invoke();
    private void OnContextOpenCacheClick(object sender, RoutedEventArgs e) => OpenCacheRequested?.Invoke();
    private void OnContextSettingsClick(object sender, RoutedEventArgs e) => OpenSettingsRequested?.Invoke();
    private void OnContextExitClick(object sender, RoutedEventArgs e) => ExitRequested?.Invoke();
}
