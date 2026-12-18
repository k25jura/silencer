using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Silencer.Models;
using Silencer.Native;
using Silencer.Services;
using Silencer.ViewModels;
using WinForms = System.Windows.Forms;

namespace Silencer.Views;

public partial class OverlayWindow : Window
{
    private static readonly TimeSpan HoldDuration = TimeSpan.FromMilliseconds(2000);
    private static readonly TimeSpan MaxSoundHoldDuration = TimeSpan.FromSeconds(60);
    private static readonly Duration RootFadeInDuration = new(TimeSpan.FromMilliseconds(340));
    private static readonly Duration GlowFadeInDuration = new(TimeSpan.FromMilliseconds(420));
    private static readonly Duration RootFadeOutDuration = new(TimeSpan.FromMilliseconds(580));
    private static readonly Duration GlowFadeOutDuration = new(TimeSpan.FromMilliseconds(540));
    private static readonly Duration PulseHalfCycle = new(TimeSpan.FromMilliseconds(760));

    private static readonly DropShadowEffect BannerDropShadow = FreezeEffect(new DropShadowEffect
    {
        Color = Colors.Black,
        BlurRadius = 22,
        ShadowDepth = 0,
        Opacity = 0.95
    });

    private readonly LocalizationService _localization;
    private readonly DispatcherTimer _holdTimer;
    private readonly DispatcherTimer _maxSoundHoldTimer;
    private int _displayGeneration;
    private bool _isClosing;
    private bool _isFadingOut;
    private bool _waitingForSoundEnd;
    private bool _minHoldElapsed;
    private string _appliedGlowColor = string.Empty;

    public event EventHandler? FadeOutStarting;

    internal string ActiveGlowColor => _appliedGlowColor;
    internal double ActiveGlowIntensity { get; private set; } = AppConfig.DefaultOverlayGlowIntensity;
    internal bool IsInlineLayout { get; private set; }
    internal bool IsVisibilityShadowVisible { get; private set; } = true;
    internal string DisplayedTitle => TitleTextControl.Text;
    internal string DisplayedSubtitle => SubtitleTextControl.Visibility == Visibility.Visible ? SubtitleTextControl.Text : string.Empty;
    internal OverlayPosition LastAppliedPosition { get; private set; } = OverlayPosition.TopCenter;

    public OverlayWindow(LocalizationService localization)
    {
        InitializeComponent();
        _localization = localization;
        DataContext = localization;

        ApplyGlowPalette(AppConfig.DefaultOverlayGlowColor);
        BannerContentStack.Effect = BannerDropShadow;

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
        ShowAlert(new OverlayAlertOptions(
            PulseEnabled: pulseEnabled,
            Position: position,
            HoldUntilSoundEnds: holdUntilSoundEnds,
            GlowColor: AppConfig.DefaultOverlayGlowColor,
            GlowIntensity: AppConfig.DefaultOverlayGlowIntensity,
            TitleText: null,
            SubtitleText: null,
            ShowSubtitle: true,
            TextInline: false,
            ShowVisibilityShadow: true));
    }

    public void ShowAlert(OverlayAlertOptions options)
    {
        if (_isClosing)
        {
            return;
        }

        int generation = ++_displayGeneration;
        _holdTimer.Stop();
        _maxSoundHoldTimer.Stop();
        _waitingForSoundEnd = options.HoldUntilSoundEnds;
        _minHoldElapsed = false;
        _isFadingOut = false;

        ApplyAlertCustomization(options);
        PositionOnActiveMonitor(options.Position);

        if (!IsVisible)
        {
            RootGrid.BeginAnimation(OpacityProperty, null);
            RootGrid.Opacity = 0.0;
            VignetteLayer.BeginAnimation(OpacityProperty, null);
            VignetteLayer.Opacity = 0.0;
            WarningIcon.BeginAnimation(OpacityProperty, null);
            WarningIcon.Opacity = 1.0;

            Show();
            PositionOnActiveMonitor(options.Position);
        }

        Topmost = true;

        double targetGlow = ActiveGlowIntensity;
        if (UiMotion.IsEnabled)
        {
            // Smooth fade-in from current animated opacity (From = null enables seamless retrigger handoff)
            var rootFadeIn = new DoubleAnimation
            {
                To = 1.0,
                Duration = RootFadeInDuration,
                EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
            };
            RootGrid.BeginAnimation(OpacityProperty, rootFadeIn);

            var glowFadeIn = new DoubleAnimation
            {
                To = targetGlow,
                Duration = GlowFadeInDuration,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut }
            };

            // Defer breathing pulse until glow fade-in completes so it never fights the entrance curve
            if (options.PulseEnabled && targetGlow > 0.01)
            {
                glowFadeIn.Completed += (_, _) =>
                {
                    if (!_isClosing && !_isFadingOut && generation == _displayGeneration && IsVisible && UiMotion.IsEnabled)
                    {
                        StartBreathingPulse(targetGlow);
                    }
                };
            }

            VignetteLayer.BeginAnimation(OpacityProperty, glowFadeIn);

            // Smoothly return icon opacity to 1.0 before any pulse cycle starts
            var iconReset = new DoubleAnimation
            {
                To = 1.0,
                Duration = RootFadeInDuration,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut }
            };
            WarningIcon.BeginAnimation(OpacityProperty, iconReset);
        }
        else
        {
            StopAllAnimations();
            RootGrid.Opacity = 1.0;
            VignetteLayer.Opacity = targetGlow;
            WarningIcon.Opacity = 1.0;
        }

        _holdTimer.Start();

        if (options.HoldUntilSoundEnds)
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
        StopAllAnimations();
        try
        {
            Close();
        }
        catch
        {
            // Window may already be closing as part of application shutdown.
        }
    }

    internal void ApplyAlertCustomization(OverlayAlertOptions options)
    {
        string normalizedHex = AppConfig.NormalizeHexColor(options.GlowColor);
        ApplyGlowPalette(normalizedHex);

        double glowIntensity = double.IsFinite(options.GlowIntensity)
            ? Math.Clamp(options.GlowIntensity, AppConfig.MinOverlayGlowIntensity, AppConfig.MaxOverlayGlowIntensity)
            : AppConfig.DefaultOverlayGlowIntensity;
        ActiveGlowIntensity = glowIntensity;

        bool showShadow = options.ShowVisibilityShadow;
        IsVisibilityShadowVisible = showShadow;
        VisibilityShadowHalo.Visibility = showShadow ? Visibility.Visible : Visibility.Collapsed;
        BannerContentStack.Effect = showShadow ? BannerDropShadow : null;

        DarkBackingLayer.Visibility = showShadow && glowIntensity > 0.01 ? Visibility.Visible : Visibility.Collapsed;
        DarkBackingLayer.Opacity = showShadow ? glowIntensity : 0.0;

        string title = string.IsNullOrWhiteSpace(options.TitleText)
            ? _localization["Overlay_KeepItDown"]
            : options.TitleText.Trim();
        string subtitle = string.IsNullOrWhiteSpace(options.SubtitleText)
            ? _localization["Overlay_Subtitle"]
            : options.SubtitleText.Trim();

        bool showSubtitle = options.ShowSubtitle && !string.IsNullOrWhiteSpace(subtitle);
        bool inline = options.TextInline;
        IsInlineLayout = inline;

        TitleTextControl.Text = title;
        SubtitleTextControl.Text = subtitle;
        SubtitleTextControl.Visibility = showSubtitle ? Visibility.Visible : Visibility.Collapsed;

        if (inline)
        {
            TextStack.Orientation = Orientation.Horizontal;
            InlineSeparator.Visibility = showSubtitle ? Visibility.Visible : Visibility.Collapsed;
            TitleTextControl.FontSize = 24;
            SubtitleTextControl.FontSize = 18;
            SubtitleTextControl.Margin = new Thickness(0, 2, 0, 0);
            WarningIcon.Width = 34;
            WarningIcon.Height = 34;
            WarningIcon.Margin = new Thickness(0, 0, 12, 0);
        }
        else
        {
            TextStack.Orientation = Orientation.Vertical;
            InlineSeparator.Visibility = Visibility.Collapsed;
            TitleTextControl.FontSize = 30;
            SubtitleTextControl.FontSize = 14.5;
            SubtitleTextControl.Margin = new Thickness(0, -3, 0, 0);
            double iconSize = showSubtitle ? 52 : 36;
            WarningIcon.Width = iconSize;
            WarningIcon.Height = iconSize;
            WarningIcon.Margin = new Thickness(0, 0, showSubtitle ? 16 : 12, 0);
        }
    }

    private void ApplyGlowPalette(string hex)
    {
        if (string.Equals(_appliedGlowColor, hex, StringComparison.Ordinal))
        {
            return;
        }

        _appliedGlowColor = hex;
        var baseColor = ParseRgbHex(hex);
        var brightAccent = BlendTowardsWhite(baseColor, 0.16);
        var exclamationAccent = BlendTowardsWhite(baseColor, 0.24);
        var darkTintFill = Color.FromArgb(0x88, (byte)(baseColor.R / 10), (byte)(baseColor.G / 10), (byte)(baseColor.B / 10));

        TopEdgeGlow.Fill = CreateEdgeBrush(baseColor, new Point(0, 0), new Point(0, 1), 0xB8, 0x52);
        BottomEdgeGlow.Fill = CreateEdgeBrush(baseColor, new Point(0, 1), new Point(0, 0), 0xB8, 0x52);
        LeftEdgeGlow.Fill = CreateEdgeBrush(baseColor, new Point(0, 0), new Point(1, 0), 0xA8, 0x44);
        RightEdgeGlow.Fill = CreateEdgeBrush(baseColor, new Point(1, 0), new Point(0, 0), 0xA8, 0x44);

        TopLeftCornerGlow.Fill = CreateCornerBrush(baseColor, new Point(0, 0));
        TopRightCornerGlow.Fill = CreateCornerBrush(baseColor, new Point(1, 0));
        BottomLeftCornerGlow.Fill = CreateCornerBrush(baseColor, new Point(0, 1));
        BottomRightCornerGlow.Fill = CreateCornerBrush(baseColor, new Point(1, 1));

        IconOutlinePath.Fill = FreezeBrush(new SolidColorBrush(darkTintFill));
        IconAccentPath.Stroke = FreezeBrush(new SolidColorBrush(brightAccent));
        IconExclamationStem.Stroke = FreezeBrush(new SolidColorBrush(exclamationAccent));
        IconExclamationDot.Fill = FreezeBrush(new SolidColorBrush(exclamationAccent));
    }

    private void StartBreathingPulse(double peakGlowOpacity)
    {
        var vignettePulse = new DoubleAnimation
        {
            From = peakGlowOpacity,
            To = peakGlowOpacity * 0.50,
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

    private void StopAllAnimations()
    {
        RootGrid.BeginAnimation(OpacityProperty, null);
        RootGrid.Opacity = 0.0;
        VignetteLayer.BeginAnimation(OpacityProperty, null);
        VignetteLayer.Opacity = 0.0;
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
        _isFadingOut = true;
        FadeOutStarting?.Invoke(this, EventArgs.Empty);

        // Smoothly dissolve glow from its current pulse opacity to 0 (no snap or cliff drop)
        var glowFadeOut = new DoubleAnimation
        {
            To = 0.0,
            Duration = GlowFadeOutDuration,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut }
        };
        VignetteLayer.BeginAnimation(OpacityProperty, glowFadeOut);

        var iconSettle = new DoubleAnimation
        {
            To = 0.85,
            Duration = GlowFadeOutDuration,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut }
        };
        WarningIcon.BeginAnimation(OpacityProperty, iconSettle);

        var rootFadeOut = new DoubleAnimation
        {
            To = 0.0,
            Duration = RootFadeOutDuration,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };

        rootFadeOut.Completed += (_, _) =>
        {
            if (!_isClosing && generation == _displayGeneration && IsVisible)
            {
                StopAllAnimations();
                Hide();
            }
        };

        RootGrid.BeginAnimation(OpacityProperty, rootFadeOut);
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

    internal void ApplyBannerPosition(
        OverlayPosition position,
        double topInset,
        double bottomInset,
        double leftInset,
        double rightInset)
    {
        LastAppliedPosition = position;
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
            case OverlayPosition.MiddleLeft:
                WarningBanner.HorizontalAlignment = HorizontalAlignment.Left;
                WarningBanner.VerticalAlignment = VerticalAlignment.Center;
                WarningBanner.Margin = new Thickness(leftInset, 0, 0, 0);
                break;
            case OverlayPosition.Center:
                WarningBanner.HorizontalAlignment = HorizontalAlignment.Center;
                WarningBanner.VerticalAlignment = VerticalAlignment.Center;
                WarningBanner.Margin = new Thickness(0);
                break;
            case OverlayPosition.MiddleRight:
                WarningBanner.HorizontalAlignment = HorizontalAlignment.Right;
                WarningBanner.VerticalAlignment = VerticalAlignment.Center;
                WarningBanner.Margin = new Thickness(0, 0, rightInset, 0);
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

    private static Color ParseRgbHex(string hex)
    {
        var normalized = AppConfig.NormalizeHexColor(hex);
        byte r = Convert.ToByte(normalized.Substring(1, 2), 16);
        byte g = Convert.ToByte(normalized.Substring(3, 2), 16);
        byte b = Convert.ToByte(normalized.Substring(5, 2), 16);
        return Color.FromRgb(r, g, b);
    }

    private static Color BlendTowardsWhite(Color color, double factor)
    {
        byte r = (byte)Math.Clamp(Math.Round(color.R + ((255 - color.R) * factor)), 0, 255);
        byte g = (byte)Math.Clamp(Math.Round(color.G + ((255 - color.G) * factor)), 0, 255);
        byte b = (byte)Math.Clamp(Math.Round(color.B + ((255 - color.B) * factor)), 0, 255);
        return Color.FromRgb(r, g, b);
    }

    private static LinearGradientBrush CreateEdgeBrush(Color rgb, Point start, Point end, byte alphaStart, byte alphaMid)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = start,
            EndPoint = end
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(alphaStart, rgb.R, rgb.G, rgb.B), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(alphaMid, rgb.R, rgb.G, rgb.B), 0.38));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, rgb.R, rgb.G, rgb.B), 1.0));
        brush.Freeze();
        return brush;
    }

    private static RadialGradientBrush CreateCornerBrush(Color rgb, Point anchor)
    {
        var brush = new RadialGradientBrush
        {
            Center = anchor,
            GradientOrigin = anchor,
            RadiusX = 1.0,
            RadiusY = 1.0
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x9C, rgb.R, rgb.G, rgb.B), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x3A, rgb.R, rgb.G, rgb.B), 0.45));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, rgb.R, rgb.G, rgb.B), 1.0));
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush FreezeBrush(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static DropShadowEffect FreezeEffect(DropShadowEffect effect)
    {
        effect.Freeze();
        return effect;
    }
}
