using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Charon.App.Services;
using Charon.App.ViewModels;
using Charon.App.Views;
using Charon.Core.Models;
using Charon.Core.Services;

namespace Charon.App;

public partial class MainWindow : Window
{
    private static readonly IEasingFunction PanelEaseOut = new CubicEase { EasingMode = EasingMode.EaseOut };
    private static readonly IEasingFunction PanelEaseIn = new CubicEase { EasingMode = EasingMode.EaseIn };

    private readonly MainViewModel _viewModel;
    private readonly GlobalHotkeyService _hotkeyService = new();
    private readonly TrayIconService _trayService;
    private readonly FloatingOrbWindow _floatingOrb = new();
    private readonly DispatcherTimer _autoCollapseTimer;

    private IntPtr _hwnd;
    private OrbDockState _orbDockState;
    private ScreenRect _panelPhysicalRect;
    private bool _isCollapsed = true;
    private bool _isTransitioning;
    private int _panelTransitionVersion;
    private bool _isMovingWindow;
    private bool _isDraggingOut;
    private bool _isDraggingIn;
    private bool _isModalOpen;
    private bool _isContextMenuOpen;
    private bool _isExiting;
    private DateTime? _inactiveOutsideSince;

    private Point _dragStartPoint;
    private TransferItemViewModel? _dragCandidate;

    public MainWindow()
    {
        InitializeComponent();

        var settings = StorageService.LoadSettings();
        var storage = new StorageService(settings.ResolveStorageRoot());
        _viewModel = new MainViewModel(settings, storage);
        DataContext = _viewModel;

        bool autoStart = AutoStartService.IsEnabled();
        settings.LaunchOnStartup = autoStart;

        _trayService = new TrayIconService(autoStart);
        Icon = _trayService.WindowIconSource;

        _viewModel.ConfirmPinnedDeletionRequested += ShowPinnedDeleteConfirm;
        _viewModel.PreviewImageRequested += OpenImagePreview;
        _viewModel.FocusTextCardRequested += FocusTextCardEditor;

        _trayService.ToggleWindowRequested += (_, _) => Dispatcher.Invoke(ToggleWindowVisibility);
        _trayService.AutoStartToggled += (_, enabled) => Dispatcher.Invoke(() => ApplyAutoStart(enabled));
        _trayService.ResetPositionRequested += (_, _) => Dispatcher.Invoke(ResetPositions);
        _trayService.OpenCacheDirectoryRequested += (_, _) => Dispatcher.Invoke(OpenCacheDirectory);
        _trayService.OpenSettingsRequested += (_, _) => Dispatcher.Invoke(OpenSettingsDialog);
        _trayService.ExitRequested += (_, _) => Dispatcher.Invoke(ExitApplication);

        _floatingOrb.OpenRequested += () => Dispatcher.Invoke(() => OpenPanel(isDragReveal: false, focusWindow: true));
        _floatingOrb.DragRevealRequested += () => Dispatcher.Invoke(() => OpenPanel(isDragReveal: true, focusWindow: false));
        _floatingOrb.DirectDropReceived += data => Dispatcher.Invoke(async () => await HandleExternalDataDropAsync(data));
        _floatingOrb.OrbStateChanged += state => Dispatcher.Invoke(() => OnOrbStateChanged(state));
        _floatingOrb.NewTextRequested += () => Dispatcher.Invoke(() =>
        {
            OpenPanel(isDragReveal: false, focusWindow: true);
            _viewModel.CreateNewTextCard();
        });
        _floatingOrb.OpenCacheRequested += () => Dispatcher.Invoke(OpenCacheDirectory);
        _floatingOrb.OpenSettingsRequested += () => Dispatcher.Invoke(OpenSettingsDialog);
        _floatingOrb.ExitRequested += () => Dispatcher.Invoke(ExitApplication);

        _hotkeyService.HotkeyPressed += (_, _) => Dispatcher.Invoke(ToggleWindowVisibility);

        _autoCollapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _autoCollapseTimer.Tick += OnAutoCollapseWatchTick;

        SourceInitialized += OnWindowSourceInitialized;
        Loaded += OnWindowLoaded;
        SizeChanged += OnWindowSizeChanged;
        Deactivated += OnWindowDeactivated;
        PreviewKeyDown += OnWindowPreviewKeyDown;
        PreviewDragEnter += OnWindowDragEnter;
        PreviewDragOver += OnWindowDragOver;
        PreviewDragLeave += OnWindowDragLeave;
        PreviewDrop += OnWindowDrop;
        Closing += OnWindowClosing;
    }

    /// <summary>
    /// Initializes native HWND & global hotkey without flashing MainWindow, then shows the Floating Orb.
    /// </summary>
    public void InitializeAndShowOrb()
    {
        var helper = new WindowInteropHelper(this);
        _hwnd = helper.EnsureHandle();

        InitializeOrbBounds();
        _isCollapsed = true;
        _floatingOrb.PositionAndShow(_orbDockState, animateEnter: true, tuckAfterDelay: true);
        _autoCollapseTimer.Start();

        _ = Task.Delay(500).ContinueWith(_ =>
        {
            if (_isCollapsed)
                NativeMethods.TrimWorkingSet();
        });
    }

    public void WakeFromSecondInstance()
    {
        Dispatcher.Invoke(() => OpenPanel(isDragReveal: false, focusWindow: true));
    }

    private void OnWindowSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.SetToolWindowStyle(_hwnd, noActivate: false);

        RegisterConfiguredHotkey();
        HotkeyFooterText.Text = _viewModel.Settings.FormatHotkeyDisplay();
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        HotkeyFooterText.Text = _viewModel.Settings.FormatHotkeyDisplay();
    }

    private void InitializeOrbBounds()
    {
        var monitors = NativeMethods.GetAllMonitors();
        double dpi = NativeMethods.GetDpiScale(_hwnd);
        int orbPx = Math.Max(44, (int)Math.Round(FloatingOrbWindow.LogicalSizeDip * dpi));
        int snapThreshold = Math.Max(20, (int)Math.Round(28 * dpi));
        int visiblePeek = Math.Max(16, (int)Math.Round(22 * dpi));
        const int dockedMargin = 0;
        var s = _viewModel.Settings;

        ScreenRect? savedOrb = null;
        if (!double.IsNaN(s.OrbLeft) && !double.IsNaN(s.OrbTop))
        {
            savedOrb = ScreenRect.FromXyWh(
                (int)Math.Round(s.OrbLeft),
                (int)Math.Round(s.OrbTop),
                orbPx,
                orbPx);
        }

        var visibleOrb = EdgeDockCalculator.EnsureOrbVisibleOrDefault(savedOrb, orbPx, monitors);
        var monitor = EdgeDockCalculator.FindContainingMonitor(visibleOrb, monitors);

        if (savedOrb is null)
        {
            // First launch: snap to outer edge and auto-tuck cleanly
            _orbDockState = EdgeDockCalculator.EvaluateOrbDock(visibleOrb, monitors, snapThreshold, visiblePeek, dockedMargin);
        }
        else if (s.OrbDockEdge != DockEdge.None && EdgeDockCalculator.IsOuterPhysicalEdge(monitor, s.OrbDockEdge, monitors))
        {
            _orbDockState = EdgeDockCalculator.ComputeOrbDockForEdge(visibleOrb, monitor, s.OrbDockEdge, visiblePeek, dockedMargin);
        }
        else
        {
            _orbDockState = EdgeDockCalculator.EvaluateOrbDock(visibleOrb, monitors, snapThreshold, visiblePeek, dockedMargin);
        }
    }

    private void RegisterConfiguredHotkey()
    {
        var s = _viewModel.Settings;
        var (ok, err) = _hotkeyService.Register(_hwnd, s.HotkeyModifiers, s.HotkeyVirtualKey);
        HotkeyFooterText.Text = s.FormatHotkeyDisplay();
        if (!ok && !string.IsNullOrEmpty(err))
            _viewModel.ShowToast(err);
    }

    #region Floating Orb & Panel Open / Collapse

    private async void OpenPanel(bool isDragReveal, bool focusWindow)
    {
        int ver = ++_panelTransitionVersion;
        _isTransitioning = true;
        _inactiveOutsideSince = null;
        _viewModel.RefreshExternalReferences();

        var monitors = NativeMethods.GetAllMonitors();
        double dpi = NativeMethods.GetDpiScale(_hwnd);
        var s = _viewModel.Settings;

        int panelW = s.WindowWidth > 200 ? (int)Math.Round(s.WindowWidth) : (int)Math.Round(368 * dpi);
        int panelH = s.WindowHeight > 240 ? (int)Math.Round(s.WindowHeight) : (int)Math.Round(640 * dpi);

        _panelPhysicalRect = EdgeDockCalculator.ComputePanelRectNearOrb(_orbDockState.ExpandedRect, panelW, panelH, monitors);
        _isCollapsed = false;

        if (isDragReveal)
        {
            _floatingOrb.HideOrbImmediate();
        }
        else
        {
            _ = _floatingOrb.HideOrbAnimatedAsync();
        }

        // Choose subtle slide origin matching the orb's side of the screen
        var (originX, originY, offsetX, offsetY) = ComputePanelTransitionVectors();
        MainWindowFrame.RenderTransformOrigin = new Point(originX, originY);

        ResetPanelAnimations();
        MainWindowFrame.Opacity = isDragReveal ? 0.55 : 0.0;
        PanelScale.ScaleX = isDragReveal ? 0.97 : 0.93;
        PanelScale.ScaleY = isDragReveal ? 0.97 : 0.93;
        PanelTranslate.X = isDragReveal ? offsetX * 0.4 : offsetX;
        PanelTranslate.Y = isDragReveal ? offsetY * 0.4 : offsetY;

        if (!IsVisible)
            Show();

        NativeMethods.SetWindowBoundsPhysical(_hwnd, _panelPhysicalRect, activate: focusWindow);

        if (isDragReveal)
        {
            WindowAnimationHelper.AnimateOverlayShow(DropOverlay, 110);
        }
        else if (focusWindow)
        {
            Activate();
            NativeMethods.SetForegroundWindow(_hwnd);
        }

        var dur = TimeSpan.FromMilliseconds(isDragReveal ? 95 : 180);
        MainWindowFrame.BeginAnimation(OpacityProperty, new DoubleAnimation(MainWindowFrame.Opacity, 1.0, dur) { EasingFunction = PanelEaseOut });
        PanelScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(PanelScale.ScaleX, 1.0, dur) { EasingFunction = PanelEaseOut });
        PanelScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(PanelScale.ScaleY, 1.0, dur) { EasingFunction = PanelEaseOut });
        PanelTranslate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(PanelTranslate.X, 0.0, dur) { EasingFunction = PanelEaseOut });
        PanelTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(PanelTranslate.Y, 0.0, dur) { EasingFunction = PanelEaseOut });

        await Task.Delay(isDragReveal ? 105 : 190);
        if (ver == _panelTransitionVersion)
            _isTransitioning = false;
    }

    private async void CollapseToOrb()
    {
        if (_isCollapsed)
            return;

        int ver = ++_panelTransitionVersion;
        _isTransitioning = true;

        if (_hwnd != IntPtr.Zero && NativeMethods.GetWindowRect(_hwnd, out var rawRect))
        {
            var r = rawRect.ToScreenRect();
            if (r.Width > 200 && r.Height > 240)
            {
                _panelPhysicalRect = r;
                PersistPanelSize(r);
            }
        }

        _isDraggingIn = false;
        DropOverlay.Visibility = Visibility.Collapsed;
        _inactiveOutsideSince = null;
        _isCollapsed = true;

        var (originX, originY, offsetX, offsetY) = ComputePanelTransitionVectors();
        MainWindowFrame.RenderTransformOrigin = new Point(originX, originY);

        var dur = TimeSpan.FromMilliseconds(145);
        MainWindowFrame.BeginAnimation(OpacityProperty, new DoubleAnimation(MainWindowFrame.Opacity, 0.0, dur) { EasingFunction = PanelEaseIn });
        PanelScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(PanelScale.ScaleX, 0.94, dur) { EasingFunction = PanelEaseIn });
        PanelScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(PanelScale.ScaleY, 0.94, dur) { EasingFunction = PanelEaseIn });
        PanelTranslate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(PanelTranslate.X, offsetX * 0.85, dur) { EasingFunction = PanelEaseIn });
        PanelTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(PanelTranslate.Y, offsetY * 0.85, dur) { EasingFunction = PanelEaseIn });

        await Task.Delay(150);
        if (ver != _panelTransitionVersion)
            return;

        Hide();
        ResetPanelAnimations();

        // Re-validate orb against currently connected monitors before showing
        var monitors = NativeMethods.GetAllMonitors();
        double dpi = _floatingOrb.GetCurrentDpiScale();
        int orbPx = _floatingOrb.GetPhysicalSizePx();
        int visiblePeek = Math.Max(16, (int)Math.Round(22 * dpi));

        var validOrb = EdgeDockCalculator.EnsureOrbVisibleOrDefault(_orbDockState.ExpandedRect, orbPx, monitors);
        var monitor = EdgeDockCalculator.FindContainingMonitor(validOrb, monitors);
        _orbDockState = _orbDockState.Edge != DockEdge.None && EdgeDockCalculator.IsOuterPhysicalEdge(monitor, _orbDockState.Edge, monitors)
            ? EdgeDockCalculator.ComputeOrbDockForEdge(validOrb, monitor, _orbDockState.Edge, visiblePeek, dockedMarginPx: 0)
            : new OrbDockState(DockEdge.None, monitor, validOrb, validOrb);

        _floatingOrb.PositionAndShow(_orbDockState, animateEnter: true, tuckAfterDelay: true);
        _isTransitioning = false;

        _ = Task.Delay(500).ContinueWith(_ =>
        {
            if (_isCollapsed)
                NativeMethods.TrimWorkingSet();
        });
    }

    private (double OriginX, double OriginY, double OffsetX, double OffsetY) ComputePanelTransitionVectors()
    {
        if (_orbDockState.Edge == DockEdge.Left)
            return (0.06, 0.5, -14, 0);
        if (_orbDockState.Edge == DockEdge.Right)
            return (0.94, 0.5, 14, 0);
        if (_orbDockState.Edge == DockEdge.Top)
            return (0.5, 0.06, 0, -12);

        bool onRight = _orbDockState.ExpandedRect.CenterX >= _panelPhysicalRect.CenterX;
        return onRight ? (0.85, 0.5, 10, 0) : (0.15, 0.5, -10, 0);
    }

    private void ResetPanelAnimations()
    {
        MainWindowFrame.BeginAnimation(OpacityProperty, null);
        PanelScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        PanelScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        PanelTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        PanelTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        MainWindowFrame.Opacity = 1.0;
        PanelScale.ScaleX = 1.0;
        PanelScale.ScaleY = 1.0;
        PanelTranslate.X = 0;
        PanelTranslate.Y = 0;
    }

    private void ToggleWindowVisibility()
    {
        if (_isCollapsed || !IsVisible)
            OpenPanel(isDragReveal: false, focusWindow: true);
        else
            CollapseToOrb();
    }

    private void OnOrbStateChanged(OrbDockState newState)
    {
        _orbDockState = newState;
        _viewModel.Settings.OrbLeft = newState.ExpandedRect.Left;
        _viewModel.Settings.OrbTop = newState.ExpandedRect.Top;
        _viewModel.Settings.OrbDockEdge = newState.Edge;
        _viewModel.SaveSettingsSafe();
    }

    private void OnTitleBarMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
            return;

        _isMovingWindow = true;
        _inactiveOutsideSince = null;
        try
        {
            DragMove();
        }
        catch
        {
            // Ignore if mouse already released
        }
        finally
        {
            _isMovingWindow = false;
            if (_hwnd != IntPtr.Zero && NativeMethods.GetWindowRect(_hwnd, out var rawRect))
            {
                _panelPhysicalRect = rawRect.ToScreenRect();
                PersistPanelSize(_panelPhysicalRect);
            }
        }
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!IsLoaded || _isCollapsed || _hwnd == IntPtr.Zero)
            return;

        if (NativeMethods.GetWindowRect(_hwnd, out var rect))
        {
            _panelPhysicalRect = rect.ToScreenRect();
            PersistPanelSize(_panelPhysicalRect);
        }
    }

    private void PersistPanelSize(ScreenRect rect)
    {
        var s = _viewModel.Settings;
        s.WindowWidth = rect.Width;
        s.WindowHeight = rect.Height;
        _viewModel.SaveSettingsSafe();
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (CanAutoCollapseNow())
        {
            _inactiveOutsideSince ??= DateTime.UtcNow;
        }
    }

    private void OnAutoCollapseWatchTick(object? sender, EventArgs e)
    {
        if (_isCollapsed || !IsVisible)
            return;

        // Guard against stuck drop overlay if an external drag was cancelled outside via Esc
        if (DropOverlay.Visibility == Visibility.Visible &&
            System.Windows.Forms.Control.MouseButtons == System.Windows.Forms.MouseButtons.None)
        {
            _isDraggingIn = false;
            WindowAnimationHelper.AnimateOverlayHide(DropOverlay, 105);
        }

        if (!CanAutoCollapseNow())
        {
            _inactiveOutsideSince = null;
            return;
        }

        // Keep panel open while active (user is actively browsing/reading inside Charon)
        if (IsActive)
        {
            _inactiveOutsideSince = null;
            return;
        }

        if (_hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(_hwnd, out var winRect) ||
            !NativeMethods.GetCursorPos(out var pt))
        {
            return;
        }

        const int pad = 4;
        bool cursorInside = pt.X >= winRect.Left - pad && pt.X <= winRect.Right + pad &&
                            pt.Y >= winRect.Top - pad && pt.Y <= winRect.Bottom + pad;

        if (cursorInside)
        {
            _inactiveOutsideSince = null;
            return;
        }

        _inactiveOutsideSince ??= DateTime.UtcNow;
        if ((DateTime.UtcNow - _inactiveOutsideSince.Value).TotalMilliseconds >= 260)
        {
            CollapseToOrb();
        }
    }

    private bool CanAutoCollapseNow() =>
        !_isCollapsed &&
        !_isTransitioning &&
        IsVisible &&
        !_viewModel.IsPinned &&
        !_isMovingWindow &&
        !_isDraggingOut &&
        !_isDraggingIn &&
        !_isModalOpen &&
        !_isContextMenuOpen &&
        !_viewModel.HasActiveTextEditFocus &&
        !SearchBox.IsKeyboardFocusWithin;

    private void ResetPositions()
    {
        var monitors = NativeMethods.GetAllMonitors();
        double dpi = NativeMethods.GetDpiScale(_hwnd);
        int orbPx = Math.Max(44, (int)Math.Round(FloatingOrbWindow.LogicalSizeDip * dpi));
        int snapThreshold = Math.Max(20, (int)Math.Round(28 * dpi));
        int visiblePeek = Math.Max(16, (int)Math.Round(22 * dpi));

        var defaultOrb = EdgeDockCalculator.ComputeDefaultOrbRect(orbPx, monitors, marginPx: 0);
        _orbDockState = EdgeDockCalculator.EvaluateOrbDock(defaultOrb, monitors, snapThreshold, visiblePeek, dockedMarginPx: 0);

        _viewModel.Settings.OrbLeft = _orbDockState.ExpandedRect.Left;
        _viewModel.Settings.OrbTop = _orbDockState.ExpandedRect.Top;
        _viewModel.Settings.OrbDockEdge = _orbDockState.Edge;
        _viewModel.Settings.WindowWidth = Math.Round(368 * dpi);
        _viewModel.Settings.WindowHeight = Math.Round(640 * dpi);
        _viewModel.SaveSettingsSafe();

        if (_isCollapsed)
        {
            _floatingOrb.PositionAndShow(_orbDockState, animateEnter: true, tuckAfterDelay: true);
        }
        else
        {
            OpenPanel(isDragReveal: false, focusWindow: true);
        }
    }

    #endregion

    #region Drag-In & Native CF_HDROP Drag-Out

    private void OnWindowDragEnter(object sender, DragEventArgs e)
    {
        if (_isDraggingOut)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        if (CanAcceptDrop(e.Data))
        {
            _isDraggingIn = true;
            WindowAnimationHelper.AnimateOverlayShow(DropOverlay, 110);
            e.Effects = DragDropEffects.Copy;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }

        e.Handled = true;
    }

    private void OnWindowDragOver(object sender, DragEventArgs e)
    {
        if (_isDraggingOut)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        if (CanAcceptDrop(e.Data))
        {
            _isDraggingIn = true;
            if (DropOverlay.Visibility != Visibility.Visible)
                WindowAnimationHelper.AnimateOverlayShow(DropOverlay, 110);
            e.Effects = DragDropEffects.Copy;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }

        e.Handled = true;
    }

    private void OnWindowDragLeave(object sender, DragEventArgs e)
    {
        if (_hwnd != IntPtr.Zero && NativeMethods.GetWindowRect(_hwnd, out var rect) && NativeMethods.GetCursorPos(out var pt))
        {
            if (pt.X >= rect.Left + 2 && pt.X <= rect.Right - 2 && pt.Y >= rect.Top + 2 && pt.Y <= rect.Bottom - 2)
                return;
        }

        _isDraggingIn = false;
        WindowAnimationHelper.AnimateOverlayHide(DropOverlay, 105);
    }

    private async void OnWindowDrop(object sender, DragEventArgs e)
    {
        _isDraggingIn = false;
        WindowAnimationHelper.AnimateOverlayHide(DropOverlay, 105);

        if (_isDraggingOut)
        {
            e.Handled = true;
            return;
        }

        e.Handled = true;
        await HandleExternalDataDropAsync(e.Data);
    }

    private async Task HandleExternalDataDropAsync(IDataObject data)
    {
        try
        {
            if (data.GetDataPresent(DataFormats.FileDrop))
            {
                if (data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                {
                    await _viewModel.ImportPathsAsync(files);
                }
            }
            else if (data.GetDataPresent(DataFormats.UnicodeText))
            {
                var text = data.GetData(DataFormats.UnicodeText) as string;
                if (!string.IsNullOrEmpty(text))
                {
                    _viewModel.CreateNewTextCard(text);
                    _viewModel.ShowToast("已暂存文本");
                }
            }
            else if (data.GetDataPresent(DataFormats.Text))
            {
                var text = data.GetData(DataFormats.Text) as string;
                if (!string.IsNullOrEmpty(text))
                {
                    _viewModel.CreateNewTextCard(text);
                    _viewModel.ShowToast("已暂存文本");
                }
            }
        }
        catch
        {
            _viewModel.ShowToast("拖入内容解析失败");
        }
    }

    private static bool CanAcceptDrop(IDataObject data) =>
        data.GetDataPresent(DataFormats.FileDrop) ||
        data.GetDataPresent(DataFormats.UnicodeText) ||
        data.GetDataPresent(DataFormats.Text);

    private void OnCardPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: TransferItemViewModel vm })
            return;

        if (IsInsideInteractiveControl(e.OriginalSource as DependencyObject))
        {
            _dragCandidate = null;
            return;
        }

        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        _viewModel.HandleCardSelection(vm, ctrl, shift);

        if (e.ClickCount == 2)
        {
            _dragCandidate = null;
            if (vm.IsImage)
                _viewModel.RequestPreviewImage(vm);
            else if (vm.IsText)
                _viewModel.CopyItemToClipboard(vm);
            else
                _viewModel.OpenItemLocation(vm);
            return;
        }

        _dragStartPoint = e.GetPosition(this);
        _dragCandidate = vm;
    }

    private void OnCardPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragCandidate is null || e.LeftButton != MouseButtonState.Pressed)
            return;

        var currentPos = e.GetPosition(this);
        if (Math.Abs(currentPos.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(currentPos.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var itemToDrag = _dragCandidate;
        _dragCandidate = null;
        StartNativeDragOut(sender as DependencyObject ?? this, itemToDrag);
    }

    private void OnCardPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _dragCandidate = null;
    }

    private void StartNativeDragOut(DependencyObject dragSource, TransferItemViewModel activeItem)
    {
        var targets = _viewModel.GetEffectiveSelection(activeItem);
        if (targets.Count == 0)
            return;

        _isDraggingOut = true;
        try
        {
            DataObject dataObject;
            var fileTargets = targets.Where(t => !t.IsText).ToList();

            if (fileTargets.Count > 0)
            {
                var validPaths = new List<string>();
                foreach (var item in fileTargets)
                {
                    item.RefreshVisuals();
                    if (!item.IsSourceMissing && !string.IsNullOrWhiteSpace(item.EffectivePath))
                        validPaths.Add(item.EffectivePath);
                }

                if (validPaths.Count == 0)
                {
                    _viewModel.ShowToast("源文件已失效，无法拖出");
                    return;
                }

                // Native Windows CF_HDROP payload -> works seamlessly with Explorer, WeChat, QQ, Feishu, DingTalk, browsers
                dataObject = new DataObject(DataFormats.FileDrop, validPaths.ToArray());
            }
            else
            {
                string combinedText = string.Join(Environment.NewLine + Environment.NewLine, targets.Select(t => t.EditableText));
                dataObject = new DataObject(DataFormats.UnicodeText, combinedText);
            }

            // Enforce DROPEFFECT_COPY so cached copies remain intact in Charon
            var result = DragDrop.DoDragDrop(dragSource, dataObject, DragDropEffects.Copy);

            if (result != DragDropEffects.None)
            {
                _viewModel.RemoveItemsAfterDragOut(targets);
            }
        }
        catch
        {
            // Ignore cancelled OLE drag errors
        }
        finally
        {
            _isDraggingOut = false;
            DropOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private static bool IsInsideInteractiveControl(DependencyObject? source)
    {
        var cur = source;
        while (cur is not null)
        {
            if (cur is Button || cur is TextBox || cur is System.Windows.Controls.Primitives.ScrollBar)
                return true;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    #endregion

    #region Keyboard, Toolbar & Card Actions

    private async void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool inTextBox = Keyboard.FocusedElement is TextBox;

        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            switch (e.Key)
            {
                case Key.F:
                    SearchBox.Focus();
                    SearchBox.SelectAll();
                    e.Handled = true;
                    return;

                case Key.V when !inTextBox:
                    e.Handled = true;
                    await _viewModel.ImportFromClipboardAsync();
                    return;

                case Key.C when !inTextBox:
                    e.Handled = true;
                    _viewModel.CopySelectedToClipboard();
                    return;

                case Key.Z when !inTextBox && _viewModel.IsUndoVisible:
                    e.Handled = true;
                    _viewModel.UndoLastDeletion();
                    return;
            }
        }

        if (e.Key == Key.Delete && !inTextBox)
        {
            e.Handled = true;
            _viewModel.DeleteSelectedItems();
        }
        else if (e.Key == Key.Escape)
        {
            if (!string.IsNullOrEmpty(_viewModel.SearchQuery))
            {
                _viewModel.SearchQuery = string.Empty;
                e.Handled = true;
            }
            else if (inTextBox)
            {
                Keyboard.ClearFocus();
                e.Handled = true;
            }
            else
            {
                CollapseToOrb();
                e.Handled = true;
            }
        }
    }

    private void OnNewTextClick(object sender, RoutedEventArgs e) => _viewModel.CreateNewTextCard();

    private void OnClearUnpinnedClick(object sender, RoutedEventArgs e) => _viewModel.ClearUnpinnedItems();

    private void OnClearSearchClick(object sender, RoutedEventArgs e) => _viewModel.SearchQuery = string.Empty;

    private void OnUndoDeleteClick(object sender, RoutedEventArgs e) => _viewModel.UndoLastDeletion();

    private void OnHideToEdgeClick(object sender, RoutedEventArgs e) => CollapseToOrb();

    private void OnOpenSettingsClick(object sender, RoutedEventArgs e) => OpenSettingsDialog();

    private void OnScrollViewerEmptyClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is ScrollViewer)
        {
            _viewModel.ClearSelection();
            Keyboard.ClearFocus();
        }
    }

    private void OnInlineTextGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TransferItemViewModel vm })
            vm.IsEditing = true;
    }

    private void OnInlineTextLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TransferItemViewModel vm })
            vm.IsEditing = false;
    }

    private void OnCardPinClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TransferItemViewModel vm })
            _viewModel.TogglePinItem(vm);
    }

    private void OnCardCopyClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TransferItemViewModel vm })
            _viewModel.CopyItemToClipboard(vm);
    }

    private void OnCardDeleteClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TransferItemViewModel vm })
            _viewModel.DeleteItem(vm);
    }

    private void OnTextPlainClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TransferItemViewModel vm })
        {
            vm.ApplyPlainText();
            _viewModel.ShowToast("已转为纯文本");
        }
    }

    private void OnTextTrimClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TransferItemViewModel vm })
        {
            vm.ApplyRemoveBlankLines();
            _viewModel.ShowToast("已清理空行与首尾空格");
        }
    }

    private void OnImagePreviewClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TransferItemViewModel vm })
            _viewModel.RequestPreviewImage(vm);
    }

    private void OnCardContextMenuOpened(object sender, RoutedEventArgs e) => _isContextMenuOpen = true;
    private void OnCardContextMenuClosed(object sender, RoutedEventArgs e) => _isContextMenuOpen = false;

    private static TransferItemViewModel? GetMenuItemVm(object sender) =>
        (sender as FrameworkElement)?.DataContext as TransferItemViewModel;

    private void OnContextCopyClick(object sender, RoutedEventArgs e)
    {
        if (GetMenuItemVm(sender) is { } vm) _viewModel.CopyItemToClipboard(vm);
    }

    private void OnContextPreviewClick(object sender, RoutedEventArgs e)
    {
        if (GetMenuItemVm(sender) is { } vm) _viewModel.RequestPreviewImage(vm);
    }

    private void OnContextOpenLocationClick(object sender, RoutedEventArgs e)
    {
        if (GetMenuItemVm(sender) is { } vm) _viewModel.OpenItemLocation(vm);
    }

    private void OnContextPinClick(object sender, RoutedEventArgs e)
    {
        if (GetMenuItemVm(sender) is { } vm) _viewModel.TogglePinItem(vm);
    }

    private void OnContextDeleteClick(object sender, RoutedEventArgs e)
    {
        if (GetMenuItemVm(sender) is { } vm) _viewModel.DeleteItem(vm);
    }

    private void FocusTextCardEditor(TransferItemViewModel targetVm)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            var container = FindVisualChild<TextBox>(StagingItemsControl, tb => ReferenceEquals(tb.DataContext, targetVm))
                            ?? FindVisualChild<TextBox>(PinnedItemsControl, tb => ReferenceEquals(tb.DataContext, targetVm));
            if (container is not null)
            {
                container.Focus();
                container.CaretIndex = container.Text.Length;
            }
        });
    }

    private static T? FindVisualChild<T>(DependencyObject root, Func<T, bool> predicate) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed && predicate(typed))
                return typed;

            var nested = FindVisualChild(child, predicate);
            if (nested is not null)
                return nested;
        }
        return null;
    }

    #endregion

    #region Dialogs, Tray Actions & Lifecycle

    private bool ShowPinnedDeleteConfirm(string message)
    {
        _isModalOpen = true;
        try
        {
            var dialog = new ConfirmDialog(message) { Owner = this };
            return dialog.ShowDialog() == true;
        }
        finally
        {
            _isModalOpen = false;
        }
    }

    private void OpenImagePreview(TransferItemViewModel vm)
    {
        _isModalOpen = true;
        var preview = new ImagePreviewWindow(
            vm,
            item => _viewModel.CopyItemToClipboard(item),
            item => _viewModel.OpenItemLocation(item));
        preview.Closed += (_, _) => _isModalOpen = false;
        preview.Show();
    }

    private void OpenSettingsDialog()
    {
        // Do NOT force-open MainWindow when user opens Settings from the Floating Orb or System Tray!
        bool panelVisible = !_isCollapsed && IsVisible;

        _isModalOpen = true;
        try
        {
            var dialog = new SettingsWindow(_viewModel.Settings, AutoStartService.IsEnabled())
            {
                WindowStartupLocation = panelVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
            };
            if (panelVisible)
                dialog.Owner = this;

            if (dialog.ShowDialog() != true)
                return;

            var s = _viewModel.Settings;
            string oldRoot = s.ResolveStorageRoot();

            s.StorageRootPath = dialog.ResultStorageRoot;
            s.LargeFileThresholdMb = dialog.ResultLargeFileThresholdMb;
            s.AutoRemoveAfterDragOut = dialog.ResultAutoRemoveAfterDragOut;
            s.HotkeyModifiers = dialog.ResultHotkeyModifiers;
            s.HotkeyVirtualKey = dialog.ResultHotkeyVirtualKey;

            ApplyAutoStart(dialog.ResultAutoStart);
            RegisterConfiguredHotkey();
            _viewModel.SaveSettingsSafe();

            string newRoot = s.ResolveStorageRoot();
            if (!string.Equals(oldRoot, newRoot, StringComparison.OrdinalIgnoreCase))
            {
                _viewModel.ReloadFromNewStorageRoot(newRoot);
            }

            if (panelVisible)
                _viewModel.ShowToast("设置已保存");
        }
        finally
        {
            _isModalOpen = false;
        }
    }

    private void ApplyAutoStart(bool enabled)
    {
        bool ok = AutoStartService.SetEnabled(enabled);
        _viewModel.Settings.LaunchOnStartup = ok ? enabled : AutoStartService.IsEnabled();
        _trayService.UpdateAutoStartChecked(_viewModel.Settings.LaunchOnStartup);
        _viewModel.SaveSettingsSafe();
    }

    private void OpenCacheDirectory()
    {
        try
        {
            _viewModel.Storage.EnsureDirectories();
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_viewModel.Storage.CacheDirectory}\"") { UseShellExecute = true });
        }
        catch
        {
            _viewModel.ShowToast("无法打开缓存目录");
        }
    }

    private bool _isCleanedUp;

    private async void ExitApplication()
    {
        if (_isExiting) return;
        _isExiting = true;
        _autoCollapseTimer.Stop();

        if (!_isCollapsed && IsVisible)
        {
            await WindowAnimationHelper.AnimateDialogCloseAsync(
                MainWindowFrame, PanelScale, PanelTranslate, durationMs: 130, endScale: 0.94, endOffsetY: 8);
        }
        else if (_floatingOrb.IsVisible)
        {
            await _floatingOrb.HideOrbAnimatedAsync();
        }

        CleanupResources();
        Application.Current?.Shutdown();
    }

    private void CleanupResources()
    {
        if (_isCleanedUp) return;
        _isCleanedUp = true;

        _autoCollapseTimer.Stop();
        _hotkeyService.Dispose();
        _trayService.Dispose();
        _floatingOrb.Close();
        _viewModel.Dispose();
    }

    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_isExiting)
        {
            e.Cancel = true;
            CollapseToOrb();
            return;
        }

        CleanupResources();
    }

    #endregion
}
