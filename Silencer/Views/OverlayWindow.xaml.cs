using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Silencer.Native;
using Silencer.Services;
using WinForms = System.Windows.Forms;

namespace Silencer.Views;

public partial class OverlayWindow : Window
{
    private static readonly TimeSpan HoldDuration = TimeSpan.FromMilliseconds(1600);
    private static readonly Duration FadeInDuration = new(TimeSpan.FromMilliseconds(160));
    private static readonly Duration FadeOutDuration = new(TimeSpan.FromMilliseconds(360));

    private readonly DispatcherTimer _holdTimer;
    private int _displayGeneration;
    private bool _isClosing;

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

    public void ShowAlert()
    {
        if (_isClosing)
        {
            return;
        }

        _displayGeneration++;
        _holdTimer.Stop();

        PositionOnActiveMonitor();

        if (!IsVisible)
        {
            Show();
            PositionOnActiveMonitor();
        }

        // Re-assert topmost without activating so fullscreen/borderless windows stay focused.
        Topmost = true;

        var fadeIn = new DoubleAnimation
        {
            To = 1.0,
            Duration = FadeInDuration,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        RootGrid.BeginAnimation(OpacityProperty, fadeIn);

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
        try
        {
            Close();
        }
        catch
        {
            // Window may already be closing as part of application shutdown.
        }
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

            var source = PresentationSource.FromVisual(this);
            if (source?.CompositionTarget is not null)
            {
                var transform = source.CompositionTarget.TransformFromDevice;
                var topLeft = transform.Transform(new Point(bounds.Left, bounds.Top));
                var bottomRight = transform.Transform(new Point(bounds.Right, bounds.Bottom));
                Left = topLeft.X;
                Top = topLeft.Y;
                Width = Math.Max(1, bottomRight.X - topLeft.X);
                Height = Math.Max(1, bottomRight.Y - topLeft.Y);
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
    }
}
