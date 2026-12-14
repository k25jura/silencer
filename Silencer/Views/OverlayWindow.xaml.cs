using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Silencer.Native;
using Silencer.Services;
using WinForms = System.Windows.Forms;

namespace Silencer.Views;

public partial class OverlayWindow : Window
{
    private static readonly TimeSpan HoldDuration = TimeSpan.FromMilliseconds(1900);
    private static readonly Duration FadeInDuration = new(TimeSpan.FromMilliseconds(220));
    private static readonly Duration FadeOutDuration = new(TimeSpan.FromMilliseconds(460));
    private static readonly Duration PulseHalfCycle = new(TimeSpan.FromMilliseconds(580));

    private readonly DispatcherTimer _holdTimer;
    private int _displayGeneration;
    private bool _isClosing;
    private bool _isPulsing;

    public OverlayWindow(LocalizationService localization)
    {
        InitializeComponent();
        DataContext = localization;

        _holdTimer = new DispatcherTimer { Interval = HoldDuration };
        _holdTimer.Tick += OnHoldTimerTick;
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

    public void ShowAlert(bool pulseEnabled = true)
    {
        if (_isClosing)
        {
            return;
        }

        _displayGeneration++;
        _holdTimer.Stop();

        PositionOnActiveMonitor();

        bool wasVisible = IsVisible;
        if (!wasVisible)
        {
            Show();
            PositionOnActiveMonitor();
        }

        Topmost = true;

        var fadeIn = new DoubleAnimation
        {
            To = 1.0,
            Duration = FadeInDuration,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        RootGrid.BeginAnimation(OpacityProperty, fadeIn);

        if (!wasVisible)
        {
            var slideIn = new DoubleAnimation
            {
                From = -10.0,
                To = 0.0,
                Duration = FadeInDuration,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            BannerSlideTransform.BeginAnimation(TranslateTransform.YProperty, slideIn);
        }

        ConfigurePulse(pulseEnabled);
        _holdTimer.Start();
    }

    public void Shutdown()
    {
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;
        _holdTimer.Stop();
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
                    To = 0.50,
                    Duration = PulseHalfCycle,
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                };
                VignetteLayer.BeginAnimation(OpacityProperty, vignettePulse);

                var iconPulse = new DoubleAnimation
                {
                    From = 1.0,
                    To = 0.62,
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
        int generation = _displayGeneration;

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

    private void PositionOnActiveMonitor()
    {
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
                var workTop = transform.Transform(new Point(workArea.Left, workArea.Top));

                Left = topLeft.X;
                Top = topLeft.Y;
                Width = Math.Max(1, bottomRight.X - topLeft.X);
                Height = Math.Max(1, bottomRight.Y - topLeft.Y);

                // Clear any top-docked taskbar cleanly.
                double topInset = Math.Max(0.0, workTop.Y - topLeft.Y) + 28.0;
                WarningBanner.Margin = new Thickness(0, topInset, 0, 0);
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
        WarningBanner.Margin = new Thickness(0, 44, 0, 0);
    }
}
