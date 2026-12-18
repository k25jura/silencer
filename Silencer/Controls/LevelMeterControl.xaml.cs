using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Silencer.Models;
using Silencer.Services;

namespace Silencer.Controls;

public partial class LevelMeterControl : UserControl
{
    private static readonly Color NormalFillColor = Color.FromRgb(0xED, 0xED, 0xED);
    private static readonly Color AlertFillColor = Color.FromRgb(0xE5, 0x48, 0x4D);
    private static readonly Color PausedFillColor = Color.FromRgb(0x4A, 0x4A, 0x4F);
    private static readonly Color ActiveDangerColor = Color.FromArgb(0x2E, 0xE5, 0x48, 0x4D);
    private static readonly Color PausedDangerColor = Color.FromArgb(0x1E, 0x72, 0x72, 0x7A);
    private static readonly Color ActiveMarkerColor = Color.FromRgb(0xE5, 0x48, 0x4D);
    private static readonly Color PausedMarkerColor = Color.FromRgb(0x63, 0x63, 0x6B);
    private static readonly Color ActiveTrackColor = Color.FromRgb(0x1B, 0x1B, 0x1F);
    private static readonly Color PausedTrackColor = Color.FromRgb(0x15, 0x15, 0x18);

    private static readonly SolidColorBrush TickPillBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x78, 0x7A, 0x7A, 0x84)));
    private static readonly SolidColorBrush ScaleLabelBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x90)));

    private readonly SolidColorBrush _levelFillBrush = new(NormalFillColor);
    private readonly SolidColorBrush _dangerZoneBrush = new(ActiveDangerColor);
    private readonly SolidColorBrush _markerBrush = new(ActiveMarkerColor);
    private readonly SolidColorBrush _trackBrush = new(ActiveTrackColor);

    private Color _lastFillColor = NormalFillColor;
    private bool? _lastPausedVisualState;
    private bool _isDraggingThreshold;
    private bool _isPickerHovered;
    private double _currentBarHeight = 14.0;

    internal bool IsPauseBadgeVisible => IsCompactResizable && IsPaused;

    public static readonly DependencyProperty LevelDbProperty = DependencyProperty.Register(
        nameof(LevelDb),
        typeof(double),
        typeof(LevelMeterControl),
        new PropertyMetadata(AppConfig.MinThresholdDb, OnVisualPropertyChanged));

    public static readonly DependencyProperty ThresholdDbProperty = DependencyProperty.Register(
        nameof(ThresholdDb),
        typeof(double),
        typeof(LevelMeterControl),
        new FrameworkPropertyMetadata(
            AppConfig.DefaultThresholdDb,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            OnVisualPropertyChanged));

    public static readonly DependencyProperty SustainProgressProperty = DependencyProperty.Register(
        nameof(SustainProgress),
        typeof(double),
        typeof(LevelMeterControl),
        new PropertyMetadata(0.0, OnVisualPropertyChanged));

    public static readonly DependencyProperty IsAboveThresholdProperty = DependencyProperty.Register(
        nameof(IsAboveThreshold),
        typeof(bool),
        typeof(LevelMeterControl),
        new PropertyMetadata(false, OnVisualPropertyChanged));

    public static readonly DependencyProperty IsPausedProperty = DependencyProperty.Register(
        nameof(IsPaused),
        typeof(bool),
        typeof(LevelMeterControl),
        new PropertyMetadata(false, OnVisualPropertyChanged));

    public static readonly DependencyProperty IsInteractiveProperty = DependencyProperty.Register(
        nameof(IsInteractive),
        typeof(bool),
        typeof(LevelMeterControl),
        new PropertyMetadata(true, OnLayoutOptionChanged));

    public static readonly DependencyProperty ShowThresholdBadgeProperty = DependencyProperty.Register(
        nameof(ShowThresholdBadge),
        typeof(bool),
        typeof(LevelMeterControl),
        new PropertyMetadata(true, OnLayoutOptionChanged));

    public static readonly DependencyProperty IsCompactResizableProperty = DependencyProperty.Register(
        nameof(IsCompactResizable),
        typeof(bool),
        typeof(LevelMeterControl),
        new PropertyMetadata(false, OnLayoutOptionChanged));

    public LevelMeterControl()
    {
        InitializeComponent();

        LevelFillBar.Background = _levelFillBrush;
        ThresholdDangerZone.Background = _dangerZoneBrush;
        TrackBorder.Background = _trackBrush;
        TopThresholdArrow.Fill = _markerBrush;
        ThresholdLine.Background = _markerBrush;
        BottomThresholdArrow.Fill = _markerBrush;

        SizeChanged += (_, _) =>
        {
            ApplyLayoutOptions();
            RebuildTickLines();
            UpdateVisuals();
        };
        MeterTrackHost.SizeChanged += (_, _) =>
        {
            RebuildTickLines();
            UpdateVisuals();
        };
        PickerValueBadge.SizeChanged += (_, _) => PositionBadge();
    }

    public double LevelDb
    {
        get => (double)GetValue(LevelDbProperty);
        set => SetValue(LevelDbProperty, value);
    }

    public double ThresholdDb
    {
        get => (double)GetValue(ThresholdDbProperty);
        set => SetValue(ThresholdDbProperty, value);
    }

    public double SustainProgress
    {
        get => (double)GetValue(SustainProgressProperty);
        set => SetValue(SustainProgressProperty, value);
    }

    public bool IsAboveThreshold
    {
        get => (bool)GetValue(IsAboveThresholdProperty);
        set => SetValue(IsAboveThresholdProperty, value);
    }

    public bool IsPaused
    {
        get => (bool)GetValue(IsPausedProperty);
        set => SetValue(IsPausedProperty, value);
    }

    public bool IsInteractive
    {
        get => (bool)GetValue(IsInteractiveProperty);
        set => SetValue(IsInteractiveProperty, value);
    }

    public bool ShowThresholdBadge
    {
        get => (bool)GetValue(ShowThresholdBadgeProperty);
        set => SetValue(ShowThresholdBadgeProperty, value);
    }

    public bool IsCompactResizable
    {
        get => (bool)GetValue(IsCompactResizableProperty);
        set => SetValue(IsCompactResizableProperty, value);
    }

    private static void OnLayoutOptionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is LevelMeterControl meter)
        {
            meter.ApplyLayoutOptions();
            meter.RebuildTickLines();
            meter.UpdateVisuals();
        }
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is LevelMeterControl meter)
        {
            meter.UpdateVisuals();
        }
    }

    private void ApplyLayoutOptions()
    {
        BadgeRow.Height = ShowThresholdBadge ? new GridLength(24) : new GridLength(0);
        BadgeCanvas.Visibility = ShowThresholdBadge ? Visibility.Visible : Visibility.Collapsed;

        MeterTrackHost.Cursor = IsInteractive ? Cursors.Hand : null;
        ThresholdPicker.Cursor = IsInteractive ? Cursors.SizeWE : null;

        if (IsCompactResizable)
        {
            bool showLabels = ActualHeight <= 0 || ActualHeight >= 42.0;
            ScaleLabelsRow.Height = showLabels ? new GridLength(18) : new GridLength(0);
            ScaleLabelsCanvas.Visibility = showLabels ? Visibility.Visible : Visibility.Collapsed;

            double availableForTrack = ActualHeight > 0
                ? Math.Max(22.0, ActualHeight - (showLabels ? 18.0 : 0.0))
                : 28.0;

            _currentBarHeight = Math.Clamp(availableForTrack - 14.0, 10.0, 26.0);
            double trackRowHeight = Math.Min(availableForTrack, _currentBarHeight + 14.0);
            TrackRow.Height = new GridLength(trackRowHeight);
        }
        else
        {
            _currentBarHeight = 14.0;
            TrackRow.Height = new GridLength(30);
            ScaleLabelsRow.Height = new GridLength(18);
            ScaleLabelsCanvas.Visibility = Visibility.Visible;
        }
    }

    private void RebuildTickLines()
    {
        TicksCanvas.Children.Clear();
        ScaleLabelsCanvas.Children.Clear();

        double width = MeterTrackHost.ActualWidth;
        if (width <= 6)
        {
            return;
        }

        double barHeight = _currentBarHeight;
        double padV = Math.Clamp(Math.Round(barHeight * 0.22), 2.0, 4.5);
        double pillHeight = Math.Max(4.0, barHeight - (padV * 2.0));

        string[] labels = ["-60", "-45", "-30", "-15", "0"];
        int intervals = labels.Length - 1;
        for (int i = 0; i <= intervals; i++)
        {
            double x = i == 0 ? 1.0 : i == intervals ? width - 2.0 : width * i / intervals;

            // Interior section dividers only (keeps semicircular pill ends clean)
            if (i > 0 && i < intervals)
            {
                var tickPill = new Rectangle
                {
                    Width = 2.0,
                    Height = pillHeight,
                    Fill = TickPillBrush,
                    RadiusX = 1.0,
                    RadiusY = 1.0
                };
                Canvas.SetLeft(tickPill, x - 1.0);
                Canvas.SetTop(tickPill, padV);
                TicksCanvas.Children.Add(tickPill);
            }

            var tb = new TextBlock
            {
                Text = labels[i],
                Foreground = ScaleLabelBrush,
                FontFamily = FontFamily,
                FontSize = 10.5
            };
            System.Windows.Documents.Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);
            tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double labelW = tb.DesiredSize.Width;

            double labelLeft = i == 0
                ? 0.0
                : i == intervals
                    ? Math.Max(0.0, width - labelW)
                    : Math.Clamp(x - (labelW / 2.0), 0.0, Math.Max(0.0, width - labelW));

            Canvas.SetLeft(tb, labelLeft);
            Canvas.SetTop(tb, 0);
            ScaleLabelsCanvas.Children.Add(tb);
        }
    }

    private void UpdateVisuals()
    {
        double width = MeterTrackHost.ActualWidth;
        double trackAreaHeight = MeterTrackHost.ActualHeight > 0 ? MeterTrackHost.ActualHeight : TrackRow.Height.Value;
        if (width <= 2)
        {
            return;
        }

        double barHeight = _currentBarHeight;
        double barRadius = barHeight / 2.0;
        TrackBorder.Height = barHeight;
        TrackBorder.CornerRadius = new CornerRadius(barRadius);
        LevelFillBar.CornerRadius = new CornerRadius(barRadius);

        double pickerHeight = Math.Clamp(barHeight + 14.0, 22.0, Math.Max(22.0, trackAreaHeight));
        ThresholdPicker.Height = pickerHeight;
        Canvas.SetTop(ThresholdPicker, Math.Max(0.0, (trackAreaHeight - pickerHeight) / 2.0));

        double levelNorm = NormalizeDb(LevelDb);
        double thresholdNorm = NormalizeDb(ThresholdDb);
        double sustainNorm = Math.Clamp(SustainProgress, 0.0, 1.0);

        double markerX = Math.Clamp(width * thresholdNorm, 1.0, width - 1.0);

        // Subtle red tint from threshold line to 0 dBFS (desaturated when paused)
        ThresholdDangerZone.Width = Math.Max(0.0, width - markerX);

        LevelFillBar.Width = IsPaused ? 0 : width * levelNorm;

        Color targetFillColor = IsPaused
            ? PausedFillColor
            : IsAboveThreshold
                ? AlertFillColor
                : NormalFillColor;
        if (targetFillColor != _lastFillColor)
        {
            _lastFillColor = targetFillColor;
            AnimateBrushColor(_levelFillBrush, targetFillColor, 140);
        }

        UpdatePausedStateVisuals(barHeight);

        SustainProgressBar.Width = IsPaused ? 0 : width * sustainNorm;

        // ThresholdPicker is 18px wide with top/bottom rounded arrows and vertical stem centered at X=9
        Canvas.SetLeft(ThresholdPicker, markerX - 9.0);

        PickerValueText.Text = string.Format(CultureInfo.InvariantCulture, "{0:0.#} dBFS", ThresholdDb);
        PositionBadge();
    }

    private void UpdatePausedStateVisuals(double barHeight)
    {
        bool paused = IsPaused;
        bool showPauseBadge = IsCompactResizable && paused;

        // Scale the pause icon cleanly for both compact (barHeight ~10-14) and expanded (barHeight ~18-26) overlays
        double iconH = Math.Clamp(Math.Round(barHeight * 0.72), 8.0, 16.0);
        double barW = Math.Clamp(Math.Round(iconH * 0.28, 1), 2.4, 4.0);
        double gap = Math.Clamp(Math.Round(iconH * 0.28, 1), 2.4, 4.0);

        PauseBarLeft.Width = barW;
        PauseBarLeft.Height = iconH;
        PauseBarLeft.CornerRadius = new CornerRadius(barW / 2.0);
        PauseBarLeft.Margin = new Thickness(0, 0, gap, 0);

        PauseBarRight.Width = barW;
        PauseBarRight.Height = iconH;
        PauseBarRight.CornerRadius = new CornerRadius(barW / 2.0);

        bool stateChanged = _lastPausedVisualState != paused;
        if (stateChanged)
        {
            _lastPausedVisualState = paused;
            bool animate = IsLoaded && UiMotion.IsEnabled;

            AnimateBrushColor(_dangerZoneBrush, paused ? PausedDangerColor : ActiveDangerColor, animate ? 180 : 0);
            AnimateBrushColor(_markerBrush, paused ? PausedMarkerColor : ActiveMarkerColor, animate ? 180 : 0);
            AnimateBrushColor(_trackBrush, paused ? PausedTrackColor : ActiveTrackColor, animate ? 180 : 0);

            double targetZoneOpacity = paused ? 0.55 : 1.0;
            double targetTicksOpacity = paused ? 0.45 : 1.0;
            if (animate)
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                ThresholdDangerZone.BeginAnimation(OpacityProperty, new DoubleAnimation(targetZoneOpacity, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
                TicksCanvas.BeginAnimation(OpacityProperty, new DoubleAnimation(targetTicksOpacity, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
                ScaleLabelsCanvas.BeginAnimation(OpacityProperty, new DoubleAnimation(paused ? 0.55 : 1.0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
            }
            else
            {
                ThresholdDangerZone.BeginAnimation(OpacityProperty, null);
                ThresholdDangerZone.Opacity = targetZoneOpacity;
                TicksCanvas.BeginAnimation(OpacityProperty, null);
                TicksCanvas.Opacity = targetTicksOpacity;
                ScaleLabelsCanvas.BeginAnimation(OpacityProperty, null);
                ScaleLabelsCanvas.Opacity = paused ? 0.55 : 1.0;
            }
        }

        double targetBadgeOpacity = showPauseBadge ? 1.0 : 0.0;
        if (IsLoaded && UiMotion.IsEnabled)
        {
            if (Math.Abs(PauseOverlayBadge.Opacity - targetBadgeOpacity) > 0.01)
            {
                PauseOverlayBadge.BeginAnimation(OpacityProperty, new DoubleAnimation
                {
                    To = targetBadgeOpacity,
                    Duration = TimeSpan.FromMilliseconds(showPauseBadge ? 170 : 130),
                    EasingFunction = new CubicEase { EasingMode = showPauseBadge ? EasingMode.EaseOut : EasingMode.EaseIn }
                });
            }
        }
        else
        {
            PauseOverlayBadge.BeginAnimation(OpacityProperty, null);
            PauseOverlayBadge.Opacity = targetBadgeOpacity;
        }
    }

    private void AnimateBrushColor(SolidColorBrush brush, Color target, double durationMs)
    {
        if (durationMs <= 0 || !IsLoaded || !UiMotion.IsEnabled)
        {
            brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            brush.Color = target;
            return;
        }

        brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation
        {
            To = target,
            Duration = TimeSpan.FromMilliseconds(durationMs),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private void PositionBadge()
    {
        double width = MeterTrackHost.ActualWidth;
        if (width <= 2)
        {
            return;
        }

        double markerX = Math.Clamp(width * NormalizeDb(ThresholdDb), 1.0, width - 1.0);
        double badgeW = PickerValueBadge.ActualWidth > 0 ? PickerValueBadge.ActualWidth : 64.0;
        double left = Math.Clamp(markerX - (badgeW / 2.0), 0.0, Math.Max(0.0, width - badgeW));
        Canvas.SetLeft(PickerValueBadge, left);
    }

    private void OnPickerMouseEnter(object sender, MouseEventArgs e)
    {
        if (!IsInteractive || !ShowThresholdBadge)
        {
            return;
        }

        _isPickerHovered = true;
        UpdateBadgeVisibility();
    }

    private void OnPickerMouseLeave(object sender, MouseEventArgs e)
    {
        if (!IsInteractive || !ShowThresholdBadge)
        {
            return;
        }

        _isPickerHovered = false;
        UpdateBadgeVisibility();
    }

    private void UpdateBadgeVisibility()
    {
        bool show = _isPickerHovered || _isDraggingThreshold;
        double targetScale = _isDraggingThreshold ? 1.18 : _isPickerHovered ? 1.10 : 1.0;

        if (UiMotion.IsEnabled)
        {
            var anim = new DoubleAnimation
            {
                To = show ? 1.0 : 0.0,
                Duration = TimeSpan.FromMilliseconds(show ? 130 : 170),
                EasingFunction = new CubicEase { EasingMode = show ? EasingMode.EaseOut : EasingMode.EaseIn }
            };
            PickerValueBadge.BeginAnimation(OpacityProperty, anim);

            var scaleAnim = new DoubleAnimation
            {
                To = targetScale,
                Duration = TimeSpan.FromMilliseconds(140),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            ThresholdPickerScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
            ThresholdPickerScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
        }
        else
        {
            PickerValueBadge.BeginAnimation(OpacityProperty, null);
            PickerValueBadge.Opacity = show ? 1.0 : 0.0;
            ThresholdPickerScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            ThresholdPickerScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            ThresholdPickerScale.ScaleX = targetScale;
            ThresholdPickerScale.ScaleY = targetScale;
        }
    }

    private void OnMeterMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsInteractive)
        {
            return;
        }

        _isDraggingThreshold = true;
        MeterTrackHost.CaptureMouse();
        UpdateThresholdFromPoint(e.GetPosition(MeterTrackHost).X);
        UpdateBadgeVisibility();
    }

    private void OnMeterMouseMove(object sender, MouseEventArgs e)
    {
        if (_isDraggingThreshold)
        {
            UpdateThresholdFromPoint(e.GetPosition(MeterTrackHost).X);
        }
    }

    private void OnMeterMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDraggingThreshold)
        {
            _isDraggingThreshold = false;
            MeterTrackHost.ReleaseMouseCapture();
            UpdateBadgeVisibility();
        }
    }

    private void UpdateThresholdFromPoint(double x)
    {
        double width = MeterTrackHost.ActualWidth;
        if (width <= 0)
        {
            return;
        }

        double norm = Math.Clamp(x / width, 0.0, 1.0);
        double db = AppConfig.MinThresholdDb + (norm * (AppConfig.MaxThresholdDb - AppConfig.MinThresholdDb));
        ThresholdDb = Math.Round(db * 2.0) / 2.0;
    }

    private static double NormalizeDb(double db)
    {
        if (!double.IsFinite(db))
        {
            return 0.0;
        }

        return Math.Clamp(
            (db - AppConfig.MinThresholdDb) / (AppConfig.MaxThresholdDb - AppConfig.MinThresholdDb),
            0.0,
            1.0);
    }

    private static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }
}
