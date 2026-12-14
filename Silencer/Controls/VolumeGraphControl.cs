using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Silencer.Models;

namespace Silencer.Controls;

public sealed class VolumeGraphControl : FrameworkElement
{
    private const int SampleCapacity = 140;

    private static readonly SolidColorBrush BgBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x16)));
    private static readonly Pen BorderPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0x23, 0x23, 0x26))), 1.0));
    private static readonly Pen GridPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x21))), 1.0));
    private static readonly Pen LineNormalPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0xE2, 0xE2, 0xE6))), 1.65)
    {
        LineJoin = PenLineJoin.Round,
        StartLineCap = PenLineCap.Round,
        EndLineCap = PenLineCap.Round
    });
    private static readonly Pen LineAlertPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D))), 1.85)
    {
        LineJoin = PenLineJoin.Round,
        StartLineCap = PenLineCap.Round,
        EndLineCap = PenLineCap.Round
    });
    private static readonly Pen LinePausedPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0x52, 0x52, 0x58))), 1.3));
    private static readonly Pen ThresholdPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromArgb(0xCC, 0xE5, 0x48, 0x4D))), 1.25)
    {
        DashStyle = new DashStyle([4.0, 3.0], 0.0)
    });
    private static readonly SolidColorBrush ThresholdTagBg = Freeze(new SolidColorBrush(Color.FromArgb(0xDD, 0x1A, 0x12, 0x13)));
    private static readonly SolidColorBrush ThresholdTagText = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x70)));
    private static readonly SolidColorBrush AxisTextBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x63, 0x63, 0x68)));
    private static readonly LinearGradientBrush AreaNormalBrush = Freeze(new LinearGradientBrush(
        Color.FromArgb(0x36, 0xED, 0xED, 0xED),
        Color.FromArgb(0x02, 0xED, 0xED, 0xED),
        90.0));
    private static readonly LinearGradientBrush AreaAlertBrush = Freeze(new LinearGradientBrush(
        Color.FromArgb(0x48, 0xE5, 0x48, 0x4D),
        Color.FromArgb(0x04, 0xE5, 0x48, 0x4D),
        90.0));
    private static readonly Typeface LabelTypeface = new(
        new FontFamily(new Uri("pack://application:,,,/Silencer;component/Assets/Fonts/"), "./#Manrope"),
        FontStyles.Normal,
        FontWeights.Medium,
        FontStretches.Normal);

    private readonly double[] _ring = new double[SampleCapacity];
    private int _writeIndex;
    private bool _isDraggingThreshold;

    public static readonly DependencyProperty ThresholdDbProperty = DependencyProperty.Register(
        nameof(ThresholdDb),
        typeof(double),
        typeof(VolumeGraphControl),
        new FrameworkPropertyMetadata(
            AppConfig.DefaultThresholdDb,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsAboveThresholdProperty = DependencyProperty.Register(
        nameof(IsAboveThreshold),
        typeof(bool),
        typeof(VolumeGraphControl),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsPausedProperty = DependencyProperty.Register(
        nameof(IsPaused),
        typeof(bool),
        typeof(VolumeGraphControl),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public VolumeGraphControl()
    {
        Array.Fill(_ring, AppConfig.MinThresholdDb);
        ClipToBounds = true;
        Cursor = Cursors.SizeNS;
        SnapsToDevicePixels = true;
    }

    public double ThresholdDb
    {
        get => (double)GetValue(ThresholdDbProperty);
        set => SetValue(ThresholdDbProperty, value);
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

    public void PushSample(double db)
    {
        double clamped = double.IsFinite(db)
            ? Math.Clamp(db, AppConfig.MinThresholdDb, AppConfig.MaxThresholdDb)
            : AppConfig.MinThresholdDb;

        _ring[_writeIndex] = clamped;
        _writeIndex = (_writeIndex + 1) % SampleCapacity;
        InvalidateVisual();
    }

    public void ClearHistory()
    {
        Array.Fill(_ring, AppConfig.MinThresholdDb);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _isDraggingThreshold = true;
        CaptureMouse();
        UpdateThresholdFromY(e.GetPosition(this).Y);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_isDraggingThreshold)
        {
            UpdateThresholdFromY(e.GetPosition(this).Y);
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_isDraggingThreshold)
        {
            _isDraggingThreshold = false;
            ReleaseMouseCapture();
        }
    }

    private void UpdateThresholdFromY(double y)
    {
        double topPad = 8.0;
        double bottomPad = 8.0;
        double usableH = ActualHeight - topPad - bottomPad;
        if (usableH <= 1.0)
        {
            return;
        }

        double normFromBottom = 1.0 - Math.Clamp((y - topPad) / usableH, 0.0, 1.0);
        double db = AppConfig.MinThresholdDb + (normFromBottom * (AppConfig.MaxThresholdDb - AppConfig.MinThresholdDb));
        ThresholdDb = Math.Round(db * 2.0) / 2.0;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 4 || h <= 4)
        {
            return;
        }

        const double radius = 8.0;
        const double padTop = 8.0;
        const double padBottom = 8.0;
        double plotH = h - padTop - padBottom;
        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        var outerRect = new Rect(0.5, 0.5, Math.Max(0, w - 1), Math.Max(0, h - 1));
        dc.DrawRoundedRectangle(BgBrush, BorderPen, outerRect, radius, radius);

        dc.PushClip(new RectangleGeometry(new Rect(1, 1, Math.Max(0, w - 2), Math.Max(0, h - 2)), radius - 1, radius - 1));

        // Subtle horizontal reference grid (-45, -30, -15 dB)
        double[] gridLevels = [-15.0, -30.0, -45.0];
        foreach (double level in gridLevels)
        {
            double gy = DbToY(level, padTop, plotH);
            dc.DrawLine(GridPen, new Point(0, gy), new Point(w, gy));
        }

        // Waveform polyline + translucent gradient fill
        var lineGeo = new StreamGeometry();
        var areaGeo = new StreamGeometry();
        double stepX = w / (SampleCapacity - 1);

        using (var lineCtx = lineGeo.Open())
        using (var areaCtx = areaGeo.Open())
        {
            double firstDb = _ring[_writeIndex];
            double firstY = DbToY(firstDb, padTop, plotH);

            lineCtx.BeginFigure(new Point(0, firstY), isFilled: false, isClosed: false);
            areaCtx.BeginFigure(new Point(0, h), isFilled: true, isClosed: true);
            areaCtx.LineTo(new Point(0, firstY), isStroked: false, isSmoothJoin: false);

            for (int i = 1; i < SampleCapacity; i++)
            {
                int idx = (_writeIndex + i) % SampleCapacity;
                double x = i * stepX;
                double y = DbToY(_ring[idx], padTop, plotH);
                var pt = new Point(x, y);
                lineCtx.LineTo(pt, isStroked: true, isSmoothJoin: true);
                areaCtx.LineTo(pt, isStroked: false, isSmoothJoin: false);
            }

            areaCtx.LineTo(new Point(w, h), isStroked: false, isSmoothJoin: false);
        }

        lineGeo.Freeze();
        areaGeo.Freeze();

        if (!IsPaused)
        {
            dc.DrawGeometry(IsAboveThreshold ? AreaAlertBrush : AreaNormalBrush, null, areaGeo);
            dc.DrawGeometry(null, IsAboveThreshold ? LineAlertPen : LineNormalPen, lineGeo);
        }
        else
        {
            dc.DrawGeometry(null, LinePausedPen, lineGeo);
        }

        // Subtle left-side dB axis labels
        DrawAxisLabel(dc, "-15", 8, DbToY(-15.0, padTop, plotH) - 13, pixelsPerDip);
        DrawAxisLabel(dc, "-30", 8, DbToY(-30.0, padTop, plotH) - 13, pixelsPerDip);
        DrawAxisLabel(dc, "-45", 8, DbToY(-45.0, padTop, plotH) - 13, pixelsPerDip);

        // Horizontal dashed red threshold line + compact pill label
        double threshY = DbToY(ThresholdDb, padTop, plotH);
        dc.DrawLine(ThresholdPen, new Point(0, threshY), new Point(w, threshY));

        var tagText = new FormattedText(
            string.Format(CultureInfo.InvariantCulture, "{0:0.#} dB", ThresholdDb),
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            LabelTypeface,
            10.0,
            ThresholdTagText,
            pixelsPerDip);

        double tagW = tagText.Width + 10;
        double tagH = tagText.Height + 4;
        double tagX = Math.Max(4, w - tagW - 6);
        double tagY = Math.Clamp(threshY - (tagH / 2.0), 4, h - tagH - 4);
        dc.DrawRoundedRectangle(ThresholdTagBg, null, new Rect(tagX, tagY, tagW, tagH), 4, 4);
        dc.DrawText(tagText, new Point(tagX + 5, tagY + 2));

        dc.Pop();
    }

    private static void DrawAxisLabel(DrawingContext dc, string text, double x, double y, double pixelsPerDip)
    {
        var ft = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            LabelTypeface,
            9.5,
            AxisTextBrush,
            pixelsPerDip);
        dc.DrawText(ft, new Point(x, y));
    }

    private static double DbToY(double db, double padTop, double plotH)
    {
        double clamped = Math.Clamp(db, AppConfig.MinThresholdDb, AppConfig.MaxThresholdDb);
        double norm = (clamped - AppConfig.MinThresholdDb) / (AppConfig.MaxThresholdDb - AppConfig.MinThresholdDb);
        return padTop + ((1.0 - norm) * plotH);
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
