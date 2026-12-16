using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Silencer.Models;

namespace Silencer.Controls;

public partial class LevelMeterControl : UserControl
{
    private static readonly SolidColorBrush NormalFillBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xED, 0xED, 0xED)));
    private static readonly SolidColorBrush AlertFillBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D)));
    private static readonly SolidColorBrush PausedFillBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x4A, 0x4A, 0x4F)));
    private static readonly SolidColorBrush TickLineBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x38, 0x38, 0x3F)));
    private static readonly SolidColorBrush ScaleLabelBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x7A, 0x7A, 0x82)));

    private static readonly Duration BadgeFadeIn = new(TimeSpan.FromMilliseconds(130));
    private static readonly Duration BadgeFadeOut = new(TimeSpan.FromMilliseconds(170));

    private bool _isDraggingThreshold;
    private bool _isPickerHovered;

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

    private void ApplyLayoutOptions()
    {
        BadgeRow.Height = ShowThresholdBadge ? new GridLength(24) : new GridLength(0);
        BadgeCanvas.Visibility = ShowThresholdBadge ? Visibility.Visible : Visibility.Collapsed;

        MeterTrackHost.Cursor = IsInteractive ? Cursors.Hand : null;
        ThresholdPicker.Cursor = IsInteractive ? Cursors.SizeWE : null;

        if (IsCompactResizable)
        {
            TrackRow.Height = new GridLength(1, GridUnitType.Star);
            bool showLabels = ActualHeight <= 0 || ActualHeight >= 42.0;
            ScaleLabelsRow.Height = showLabels ? new GridLength(18) : new GridLength(0);
            ScaleLabelsCanvas.Visibility = showLabels ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            TrackRow.Height = new GridLength(28);
            ScaleLabelsRow.Height = new GridLength(18);
            ScaleLabelsCanvas.Visibility = Visibility.Visible;
        }
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is LevelMeterControl meter)
        {
            meter.UpdateVisuals();
        }
    }

    private void RebuildTickLines()
    {
        TicksCanvas.Children.Clear();
        ScaleLabelsCanvas.Children.Clear();
        double width = MeterTrackHost.ActualWidth;
        double trackAreaHeight = MeterTrackHost.ActualHeight > 0 ? MeterTrackHost.ActualHeight : 28.0;
        if (width <= 6)
        {
            return;
        }

        double barHeight = IsCompactResizable
            ? Math.Clamp(trackAreaHeight * 0.46, 8.0, 26.0)
            : 12.0;
        double tickHeight = IsCompactResizable
            ? Math.Clamp(barHeight + 8.0, 14.0, Math.Max(14.0, trackAreaHeight - 2.0))
            : 20.0;
        double tickTop = Math.Max(0.0, (trackAreaHeight - tickHeight) / 2.0);

        string[] labels = ["-60", "-45", "-30", "-15", "0"];
        int intervals = labels.Length - 1;
        for (int i = 0; i <= intervals; i++)
        {
            double x = i == 0 ? 1.0 : i == intervals ? width - 2.0 : width * i / intervals;
            var tick = new Rectangle
            {
                Width = 1.5,
                Height = tickHeight,
                Fill = TickLineBrush,
                RadiusX = 0.75,
                RadiusY = 0.75
            };
            Canvas.SetLeft(tick, x - 0.75);
            Canvas.SetTop(tick, tickTop);
            TicksCanvas.Children.Add(tick);

            var tb = new TextBlock
            {
                Text = labels[i],
                Foreground = ScaleLabelBrush,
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
        double trackAreaHeight = MeterTrackHost.ActualHeight > 0 ? MeterTrackHost.ActualHeight : 28.0;
        if (width <= 2)
        {
            return;
        }

        double barHeight = IsCompactResizable
            ? Math.Clamp(trackAreaHeight * 0.46, 8.0, 26.0)
            : 12.0;
        double barRadius = barHeight / 2.0;
        TrackBorder.Height = barHeight;
        TrackBorder.CornerRadius = new CornerRadius(barRadius);
        LevelFillBar.CornerRadius = new CornerRadius(barRadius);

        double pickerHeight = IsCompactResizable
            ? Math.Clamp(barHeight + 14.0, 20.0, Math.Max(20.0, trackAreaHeight))
            : 26.0;
        ThresholdPicker.Height = pickerHeight;
        ThresholdLine.Height = Math.Max(10.0, pickerHeight - 6.0);
        Canvas.SetTop(ThresholdPicker, Math.Max(0.0, (trackAreaHeight - pickerHeight) / 2.0));

        double levelNorm = NormalizeDb(LevelDb);
        double thresholdNorm = NormalizeDb(ThresholdDb);
        double sustainNorm = Math.Clamp(SustainProgress, 0.0, 1.0);

        LevelFillBar.Width = IsPaused ? 0 : width * levelNorm;
        LevelFillBar.Background = IsPaused
            ? PausedFillBrush
            : IsAboveThreshold
                ? AlertFillBrush
                : NormalFillBrush;

        SustainProgressBar.Width = IsPaused ? 0 : width * sustainNorm;

        double markerX = Math.Clamp(width * thresholdNorm, 1.0, width - 1.0);
        // ThresholdPicker is 18px wide with both arrow and 2px vertical line centered at X=9
        Canvas.SetLeft(ThresholdPicker, markerX - 9.0);

        PickerValueText.Text = string.Format(CultureInfo.InvariantCulture, "{0:0.#} dBFS", ThresholdDb);
        PositionBadge();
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
        var anim = new DoubleAnimation
        {
            To = show ? 1.0 : 0.0,
            Duration = show ? BadgeFadeIn : BadgeFadeOut,
            EasingFunction = new CubicEase { EasingMode = show ? EasingMode.EaseOut : EasingMode.EaseIn }
        };
        PickerValueBadge.BeginAnimation(OpacityProperty, anim);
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
