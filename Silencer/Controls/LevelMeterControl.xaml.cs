using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Silencer.Models;

namespace Silencer.Controls;

public partial class LevelMeterControl : UserControl
{
    private static readonly SolidColorBrush NormalFillBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xD4, 0xD4, 0xD8)));
    private static readonly SolidColorBrush AlertFillBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D)));
    private static readonly SolidColorBrush PausedFillBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x4A, 0x4A, 0x4F)));

    private bool _isDraggingThreshold;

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

    public LevelMeterControl()
    {
        InitializeComponent();
        SizeChanged += (_, _) => UpdateVisuals();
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

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is LevelMeterControl meter)
        {
            meter.UpdateVisuals();
        }
    }

    private void UpdateVisuals()
    {
        double width = MeterTrackHost.ActualWidth;
        if (width <= 2)
        {
            return;
        }

        double innerWidth = Math.Max(0, width - 2);
        double levelNorm = NormalizeDb(LevelDb);
        double thresholdNorm = NormalizeDb(ThresholdDb);
        double sustainNorm = Math.Clamp(SustainProgress, 0.0, 1.0);

        LevelFillBar.Width = IsPaused ? 0 : innerWidth * levelNorm;
        LevelFillBar.Background = IsPaused
            ? PausedFillBrush
            : IsAboveThreshold
                ? AlertFillBrush
                : NormalFillBrush;

        SustainProgressBar.Width = IsPaused ? 0 : innerWidth * sustainNorm;

        double markerX = Math.Clamp(width * thresholdNorm, 1, width - 3);
        Canvas.SetLeft(ThresholdMarker, markerX - 1);
        Canvas.SetLeft(ThresholdNotch, markerX - 3);
    }

    private void OnMeterMouseDown(object sender, MouseButtonEventArgs e)
    {
        _isDraggingThreshold = true;
        MeterTrackHost.CaptureMouse();
        UpdateThresholdFromPoint(e.GetPosition(MeterTrackHost).X);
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
        ThresholdDb = Math.Round(db, 1);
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
