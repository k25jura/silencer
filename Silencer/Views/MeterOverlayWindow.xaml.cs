using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Silencer.Models;
using Silencer.Native;
using Silencer.Services;
using Silencer.ViewModels;
using WinForms = System.Windows.Forms;

namespace Silencer.Views;

public partial class MeterOverlayWindow : Window
{
    public const double ChromeTop = 34.0;
    public const double ChromeSide = 8.0;
    public const double ChromeBottom = 8.0;

    private readonly MainViewModel _viewModel;
    private bool _isUnlocked;
    private bool _isClosing;
    private bool _suppressDeactivateLock;
    private int _visibilityGeneration;

    // Corner resize tracking in screen DIPs
    private Point _resizeStartCursorDip;
    private Rect _resizeStartCardRect;

    public event EventHandler? OpenSettingsRequested;
    public event EventHandler? ClosedByUserRequested;
    public event EventHandler<bool>? LockStateChanged;
    public event EventHandler? DeactivatedLocked;

    public MeterOverlayWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        Deactivated += OnWindowDeactivated;
        PreviewKeyDown += OnWindowPreviewKeyDown;
    }

    public bool IsUnlocked => _isUnlocked;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyWin32ClickThroughState(clickThrough: !_isUnlocked);
    }

    public void ShowOverlay(bool startUnlocked)
    {
        if (_isClosing)
        {
            return;
        }

        _visibilityGeneration++;
        RefreshAppearance();
        ApplyStoredOrDefaultBounds();

        _suppressDeactivateLock = true;
        try
        {
            ShowActivated = startUnlocked;
            bool wasVisible = IsVisible;
            if (!wasVisible)
            {
                RootGrid.BeginAnimation(OpacityProperty, null);
                RootGrid.Opacity = UiMotion.IsEnabled ? 0.0 : 1.0;
                Show();
                // Re-apply after Show once PresentationSource DPI is available
                ApplyStoredOrDefaultBounds();
            }

            Topmost = true;
            SetUnlocked(startUnlocked);

            if (UiMotion.IsEnabled)
            {
                var fadeIn = new DoubleAnimation
                {
                    To = 1.0,
                    Duration = UiMotion.Duration(180),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                RootGrid.BeginAnimation(OpacityProperty, fadeIn);
            }
            else
            {
                RootGrid.BeginAnimation(OpacityProperty, null);
                RootGrid.Opacity = 1.0;
            }
        }
        finally
        {
            _suppressDeactivateLock = false;
        }
    }

    public void HideOverlay()
    {
        if (_isClosing)
        {
            return;
        }

        int gen = ++_visibilityGeneration;
        SetUnlocked(false);
        if (!IsVisible)
        {
            return;
        }

        if (!UiMotion.IsEnabled)
        {
            RootGrid.BeginAnimation(OpacityProperty, null);
            RootGrid.Opacity = 0.0;
            Hide();
            return;
        }

        var fadeOut = new DoubleAnimation
        {
            To = 0.0,
            Duration = UiMotion.Duration(140),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fadeOut.Completed += (_, _) =>
        {
            if (!_isClosing && gen == _visibilityGeneration && IsVisible)
            {
                Hide();
            }
        };
        RootGrid.BeginAnimation(OpacityProperty, fadeOut);
    }

    public void SetUnlocked(bool unlocked)
    {
        if (_isClosing)
        {
            return;
        }

        bool changed = _isUnlocked != unlocked;
        _isUnlocked = unlocked;

        ApplyWin32ClickThroughState(clickThrough: !unlocked);

        EditChromeLayer.IsHitTestVisible = unlocked;
        EditToolbar.IsHitTestVisible = unlocked;

        if (UiMotion.IsEnabled)
        {
            var fade = new DoubleAnimation
            {
                To = unlocked ? 1.0 : 0.0,
                Duration = UiMotion.Duration(150),
                EasingFunction = new CubicEase { EasingMode = unlocked ? EasingMode.EaseOut : EasingMode.EaseIn }
            };
            EditChromeLayer.BeginAnimation(OpacityProperty, fade);
            EditToolbar.BeginAnimation(OpacityProperty, fade);
        }
        else
        {
            EditChromeLayer.BeginAnimation(OpacityProperty, null);
            EditToolbar.BeginAnimation(OpacityProperty, null);
            EditChromeLayer.Opacity = unlocked ? 1.0 : 0.0;
            EditToolbar.Opacity = unlocked ? 1.0 : 0.0;
        }

        if (unlocked && IsVisible)
        {
            _suppressDeactivateLock = true;
            try
            {
                Activate();
            }
            finally
            {
                _suppressDeactivateLock = false;
            }
        }

        if (changed)
        {
            LockStateChanged?.Invoke(this, _isUnlocked);
        }
    }

    public void RefreshAppearance()
    {
        MeterContentHost.Opacity = Math.Clamp(
            _viewModel.MeterOverlayOpacity,
            AppConfig.MinMeterOverlayOpacity,
            AppConfig.MaxMeterOverlayOpacity);
        CardBackgroundBorder.Opacity = Math.Clamp(
            _viewModel.MeterOverlayBackgroundOpacity,
            AppConfig.MinMeterOverlayBackgroundOpacity,
            AppConfig.MaxMeterOverlayBackgroundOpacity);
    }

    public void Shutdown()
    {
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;
        try
        {
            Close();
        }
        catch
        {
            // Window may already be closing as part of application shutdown.
        }
    }

    internal Rect GetCurrentCardBounds()
    {
        return new Rect(
            Left + ChromeSide,
            Top + ChromeTop,
            Math.Max(AppConfig.MinMeterOverlayWidth, Width - (ChromeSide * 2)),
            Math.Max(AppConfig.MinMeterOverlayHeight, Height - ChromeTop - ChromeBottom));
    }

    internal void ApplyCardBounds(Rect cardBounds)
    {
        double w = Math.Clamp(cardBounds.Width, AppConfig.MinMeterOverlayWidth, AppConfig.MaxMeterOverlayWidth);
        double h = Math.Clamp(cardBounds.Height, AppConfig.MinMeterOverlayHeight, AppConfig.MaxMeterOverlayHeight);
        Left = cardBounds.Left - ChromeSide;
        Top = cardBounds.Top - ChromeTop;
        Width = w + (ChromeSide * 2);
        Height = h + ChromeTop + ChromeBottom;
    }

    public static Rect ClampCardBoundsToScreens(Rect cardRect, IReadOnlyList<Rect> screenWorkAreas)
    {
        double width = Math.Clamp(cardRect.Width, AppConfig.MinMeterOverlayWidth, AppConfig.MaxMeterOverlayWidth);
        double height = Math.Clamp(cardRect.Height, AppConfig.MinMeterOverlayHeight, AppConfig.MaxMeterOverlayHeight);

        if (screenWorkAreas is null || screenWorkAreas.Count == 0)
        {
            return new Rect(cardRect.Left, cardRect.Top, width, height);
        }

        var center = new Point(cardRect.Left + (width / 2.0), cardRect.Top + (height / 2.0));
        Rect target = screenWorkAreas[0];
        double bestDistSq = double.PositiveInfinity;

        foreach (var area in screenWorkAreas)
        {
            double clampedX = Math.Clamp(center.X, area.Left, area.Right);
            double clampedY = Math.Clamp(center.Y, area.Top, area.Bottom);
            double dx = center.X - clampedX;
            double dy = center.Y - clampedY;
            double distSq = (dx * dx) + (dy * dy);
            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                target = area;
            }
        }

        double maxW = Math.Max(AppConfig.MinMeterOverlayWidth, target.Width - 16.0);
        double maxH = Math.Max(AppConfig.MinMeterOverlayHeight, target.Height - ChromeTop - 16.0);
        width = Math.Min(width, maxW);
        height = Math.Min(height, maxH);

        double minLeft = target.Left + 4.0;
        double maxLeft = Math.Max(minLeft, target.Right - width - 4.0);
        double minTop = target.Top + ChromeTop;
        double maxTop = Math.Max(minTop, target.Bottom - height - 4.0);

        double left = Math.Clamp(cardRect.Left, minLeft, maxLeft);
        double top = Math.Clamp(cardRect.Top, minTop, maxTop);

        return new Rect(left, top, width, height);
    }

    private void ApplyStoredOrDefaultBounds()
    {
        var workAreas = GetScreenWorkAreasInDips();
        double width = Math.Clamp(_viewModel.MeterOverlayWidth, AppConfig.MinMeterOverlayWidth, AppConfig.MaxMeterOverlayWidth);
        double height = Math.Clamp(_viewModel.MeterOverlayHeight, AppConfig.MinMeterOverlayHeight, AppConfig.MaxMeterOverlayHeight);

        Rect desired;
        if (_viewModel.MeterOverlayLeft.HasValue && _viewModel.MeterOverlayTop.HasValue)
        {
            desired = new Rect(_viewModel.MeterOverlayLeft.Value, _viewModel.MeterOverlayTop.Value, width, height);
        }
        else
        {
            Rect primary = workAreas.Count > 0
                ? workAreas[0]
                : new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
            double defaultLeft = primary.Right - width - 28.0;
            double defaultTop = primary.Bottom - height - 28.0;
            desired = new Rect(defaultLeft, defaultTop, width, height);
        }

        var clamped = ClampCardBoundsToScreens(desired, workAreas);
        ApplyCardBounds(clamped);
    }

    private IReadOnlyList<Rect> GetScreenWorkAreasInDips()
    {
        var areas = new List<Rect>();
        try
        {
            var source = PresentationSource.FromVisual(this);
            Matrix transform = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;

            var screens = WinForms.Screen.AllScreens;
            // Put primary screen first so index 0 is always the default fallback
            foreach (var screen in screens.OrderByDescending(s => s.Primary))
            {
                var wa = screen.WorkingArea;
                var tl = transform.Transform(new Point(wa.Left, wa.Top));
                var br = transform.Transform(new Point(wa.Right, wa.Bottom));
                areas.Add(new Rect(tl, br));
            }
        }
        catch
        {
            // Fallback handled below.
        }

        if (areas.Count == 0)
        {
            areas.Add(new Rect(0, 0, SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height));
        }

        return areas;
    }

    private Point GetCursorPositionInDips()
    {
        Win32.GetCursorPos(out var pt);
        var source = PresentationSource.FromVisual(this);
        Matrix transform = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        return transform.Transform(new Point(pt.X, pt.Y));
    }

    private void ApplyWin32ClickThroughState(bool clickThrough)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            Win32.SetOverlayClickThrough(hwnd, clickThrough);
        }
    }

    private void PersistCurrentBounds()
    {
        var clamped = ClampCardBoundsToScreens(GetCurrentCardBounds(), GetScreenWorkAreasInDips());
        ApplyCardBounds(clamped);
        _viewModel.UpdateMeterOverlayBounds(clamped.Left, clamped.Top, clamped.Width, clamped.Height);
    }

    private void OnDragSurfaceMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_isUnlocked || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        _suppressDeactivateLock = true;
        try
        {
            DragMove();
            PersistCurrentBounds();
        }
        catch
        {
            // Ignore DragMove exceptions if mouse button was released early.
        }
        finally
        {
            _suppressDeactivateLock = false;
        }
    }

    private void OnResizeDragStarted(object sender, DragStartedEventArgs e)
    {
        if (!_isUnlocked)
        {
            return;
        }

        _suppressDeactivateLock = true;
        _resizeStartCursorDip = GetCursorPositionInDips();
        _resizeStartCardRect = GetCurrentCardBounds();
    }

    private void OnResizeDragDelta(object sender, DragDeltaEventArgs e)
    {
        if (!_isUnlocked || sender is not Thumb { Tag: string corner })
        {
            return;
        }

        var cursor = GetCursorPositionInDips();
        double dx = cursor.X - _resizeStartCursorDip.X;
        double dy = cursor.Y - _resizeStartCursorDip.Y;

        double left = _resizeStartCardRect.Left;
        double top = _resizeStartCardRect.Top;
        double width = _resizeStartCardRect.Width;
        double height = _resizeStartCardRect.Height;

        if (corner.Contains('E'))
        {
            width = Math.Clamp(_resizeStartCardRect.Width + dx, AppConfig.MinMeterOverlayWidth, AppConfig.MaxMeterOverlayWidth);
        }
        else if (corner.Contains('W'))
        {
            double newWidth = Math.Clamp(_resizeStartCardRect.Width - dx, AppConfig.MinMeterOverlayWidth, AppConfig.MaxMeterOverlayWidth);
            left = _resizeStartCardRect.Right - newWidth;
            width = newWidth;
        }

        if (corner.Contains('S'))
        {
            height = Math.Clamp(_resizeStartCardRect.Height + dy, AppConfig.MinMeterOverlayHeight, AppConfig.MaxMeterOverlayHeight);
        }
        else if (corner.Contains('N'))
        {
            double newHeight = Math.Clamp(_resizeStartCardRect.Height - dy, AppConfig.MinMeterOverlayHeight, AppConfig.MaxMeterOverlayHeight);
            top = _resizeStartCardRect.Bottom - newHeight;
            height = newHeight;
        }

        ApplyCardBounds(new Rect(left, top, width, height));
    }

    private void OnResizeDragCompleted(object sender, DragCompletedEventArgs e)
    {
        _suppressDeactivateLock = false;
        PersistCurrentBounds();
    }

    private void OnSettingsClicked(object sender, RoutedEventArgs e)
    {
        SetUnlocked(false);
        OpenSettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnLockClicked(object sender, RoutedEventArgs e)
    {
        SetUnlocked(false);
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e)
    {
        HideOverlay();
        ClosedByUserRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (_isUnlocked && !_suppressDeactivateLock && !_isClosing && IsVisible)
        {
            DeactivatedLocked?.Invoke(this, EventArgs.Empty);
            SetUnlocked(false);
        }
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_isUnlocked && e.Key is Key.Escape or Key.Enter)
        {
            SetUnlocked(false);
            e.Handled = true;
        }
    }
}
