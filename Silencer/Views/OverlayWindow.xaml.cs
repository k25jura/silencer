using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Silencer.Models;
using Silencer.Native;
using Silencer.Services;
using WinForms = System.Windows.Forms;

namespace Silencer.Views;

public partial class OverlayWindow : Window
{
    private static readonly TimeSpan HoldDuration = TimeSpan.FromMilliseconds(2000);
    private static readonly TimeSpan MaxSoundHoldDuration = TimeSpan.FromSeconds(60);
    private static readonly Duration FadeInDuration = new(TimeSpan.FromMilliseconds(220));
    private static readonly Duration FadeOutDuration = new(TimeSpan.FromMilliseconds(460));
    private static readonly Duration PulseHalfCycle = new(TimeSpan.FromMilliseconds(580));

    private readonly DispatcherTimer _holdTimer;
    private readonly DispatcherTimer _maxSoundHoldTimer;
    private int _displayGeneration;
    private bool _isClosing;
    private bool _isPulsing;
    private bool _waitingForSoundEnd;
    private bool _minHoldElapsed;

    public event EventHandler? FadeOutStarting;

    public OverlayWindow(LocalizationService localization)
    {
        InitializeComponent();
        DataContext = localization;

        _holdTimer = new DispatcherTimer { Interval = HoldDuration };
        _holdTimer.Tick += OnHoldTimerTick;

        _maxSoundHoldTimer = new DispatcherTimer { Interval = MaxSoundHoldDuration };
        _maxSoundHoldTimer.Tick += (_, _) =>
        {
            _waitingForSoundEnd = false;
            _maxSoundHoldTimer.Stop();
            BeginFadeOut();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero && HwndSource.FromHwnd(hwnd) is HwndSource source)
        {
            Win32.ApplyClickThroughOverlayStyles(source.Handle);
        }
    }

    public void ShowAlert(
        bool pulseEnabled = true,
        OverlayPosition position = OverlayPosition.TopCenter,
        bool holdUntilSoundEnds = false)
    {
        if (_isClosing)
        {
            return;
        }

        _displayGeneration++;
        _holdTimer.Stop();
        _maxSoundHoldTimer.Stop();
        _waitingForSoundEnd = holdUntilSoundEnds;
        _minHoldElapsed = false;

        PositionOnActiveMonitor(position);

        if (!IsVisible)
        {
            Show();
            PositionOnActiveMonitor(position);
        }

        Topmost = true;

        // Fade-only transition (no sliding/translating)
        var fadeIn = new DoubleAnimation
        {
            To = 1.0,
            Duration = FadeInDuration,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        RootGrid.BeginAnimation(OpacityProperty, fadeIn);

        ConfigurePulse(pulseEnabled);
        _holdTimer.Start();

        if (holdUntilSoundEnds)
        {
            _maxSoundHoldTimer.Start();
        }
    }

    public void NotifySoundFinished()
    {
        if (_isClosing || !_waitingForSoundEnd)
        {
            return;
        }

        _waitingForSoundEnd = false;
        _maxSoundHoldTimer.Stop();

        if (_minHoldElapsed)
        {
            BeginFadeOut();
        }
    }

    public void Shutdown()
    {
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;
        _holdTimer.Stop();
        _maxSoundHoldTimer.Stop();
        StopPulse();
        try
        {
            Close();
        }
        catch
        {
            // Window may already be closing as part of application shutdown.
        }
    }

    private void ConfigurePulse(bool pulseEnabled)
    {
        if (pulseEnabled)
        {
            if (!_isPulsing)
            {
                _isPulsing = true;

                var vignettePulse = new DoubleAnimation
                {
                    From = 1.0,
                    To = 0.48,
                    Duration = PulseHalfCycle,
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                };
                VignetteLayer.BeginAnimation(OpacityProperty, vignettePulse);

                var iconPulse = new DoubleAnimation
                {
                    From = 1.0,
                    To = 0.60,
                    Duration = PulseHalfCycle,
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                };
                WarningIcon.BeginAnimation(OpacityProperty, iconPulse);
            }
        }
        else
        {
            StopPulse();
        }
    }

    private void StopPulse()
    {
        _isPulsing = false;
        VignetteLayer.BeginAnimation(OpacityProperty, null);
        VignetteLayer.Opacity = 1.0;
        WarningIcon.BeginAnimation(OpacityProperty, null);
        WarningIcon.Opacity = 1.0;
    }

    private void OnHoldTimerTick(object? sender, EventArgs e)
    {
        _holdTimer.Stop();
        _minHoldElapsed = true;

        if (_waitingForSoundEnd)
        {
            return;
        }

        BeginFadeOut();
    }

    private void BeginFadeOut()
    {
        int generation = _displayGeneration;
        FadeOutStarting?.Invoke(this, EventArgs.Empty);

        var fadeOut = new DoubleAnimation
        {
            To = 0.0,
            Duration = FadeOutDuration,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };

        fadeOut.Completed += (_, _) =>
        {
            if (!_isClosing && generation == _displayGeneration && IsVisible)
            {
                StopPulse();
                Hide();
            }
        };

        RootGrid.BeginAnimation(OpacityProperty, fadeOut);
    }

    private void PositionOnActiveMonitor(OverlayPosition position)
    {
        double topInset = 44.0;
        double bottomInset = 44.0;
        double leftInset = 44.0;
        double rightInset = 44.0;

        try
        {
            var screen = WinForms.Screen.FromPoint(WinForms.Cursor.Position);
            var bounds = screen.Bounds;
            var workArea = screen.WorkingArea;

            var source = PresentationSource.FromVisual(this);
            if (source?.CompositionTarget is not null)
            {
                var transform = source.CompositionTarget.TransformFromDevice;
                var topLeft = transform.Transform(new Point(bounds.Left, bounds.Top));
                var bottomRight = transform.Transform(new Point(bounds.Right, bounds.Bottom));
                var workTopLeft = transform.Transform(new Point(workArea.Left, workArea.Top));
                var workBottomRight = transform.Transform(new Point(workArea.Right, workArea.Bottom));

                Left = topLeft.X;
                Top = topLeft.Y;
                Width = Math.Max(1, bottomRight.X - topLeft.X);
                Height = Math.Max(1, bottomRight.Y - topLeft.Y);

                topInset = Math.Max(0.0, workTopLeft.Y - topLeft.Y) + 36.0;
                bottomInset = Math.Max(0.0, bottomRight.Y - workBottomRight.Y) + 36.0;
                leftInset = Math.Max(0.0, workTopLeft.X - topLeft.X) + 44.0;
                rightInset = Math.Max(0.0, bottomRight.X - workBottomRight.X) + 44.0;
                ApplyBannerPosition(position, topInset, bottomInset, leftInset, rightInset);
                return;
            }
        }
        catch
        {
            // Fall back to primary screen metrics below.
        }

        Left = 0;
        Top = 0;
        Width = SystemParameters.PrimaryScreenWidth;
        Height = SystemParameters.PrimaryScreenHeight;
        ApplyBannerPosition(position, topInset, bottomInset, leftInset, rightInset);
    }

    private void ApplyBannerPosition(
        OverlayPosition position,
        double topInset,
        double bottomInset,
        double leftInset,
        double rightInset)
    {
        switch (position)
        {
            case OverlayPosition.TopLeft:
                WarningBanner.HorizontalAlignment = HorizontalAlignment.Left;
                WarningBanner.VerticalAlignment = VerticalAlignment.Top;
                WarningBanner.Margin = new Thickness(leftInset, topInset, 0, 0);
                break;
            case OverlayPosition.TopRight:
                WarningBanner.HorizontalAlignment = HorizontalAlignment.Right;
                WarningBanner.VerticalAlignment = VerticalAlignment.Top;
                WarningBanner.Margin = new Thickness(0, topInset, rightInset, 0);
                break;
            case OverlayPosition.Center:
                WarningBanner.HorizontalAlignment = HorizontalAlignment.Center;
                WarningBanner.VerticalAlignment = VerticalAlignment.Center;
                WarningBanner.Margin = new Thickness(0);
                break;
            case OverlayPosition.BottomCenter:
                WarningBanner.HorizontalAlignment = HorizontalAlignment.Center;
                WarningBanner.VerticalAlignment = VerticalAlignment.Bottom;
                WarningBanner.Margin = new Thickness(0, 0, 0, bottomInset);
                break;
            case OverlayPosition.BottomLeft:
                WarningBanner.HorizontalAlignment = HorizontalAlignment.Left;
                WarningBanner.VerticalAlignment = VerticalAlignment.Bottom;
                WarningBanner.Margin = new Thickness(leftInset, 0, 0, bottomInset);
                break;
            case OverlayPosition.BottomRight:
                WarningBanner.HorizontalAlignment = HorizontalAlignment.Right;
                WarningBanner.VerticalAlignment = VerticalAlignment.Bottom;
                WarningBanner.Margin = new Thickness(0, 0, rightInset, bottomInset);
                break;
            default:
                WarningBanner.HorizontalAlignment = HorizontalAlignment.Center;
                WarningBanner.VerticalAlignment = VerticalAlignment.Top;
                WarningBanner.Margin = new Thickness(0, topInset, 0, 0);
                break;
        }
    }
}
