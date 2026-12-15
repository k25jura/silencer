using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Silencer.Controls;

public partial class SettingSliderControl : UserControl
{
    private static readonly SolidColorBrush TickLineBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x36, 0x36, 0x3B)));
    private static readonly SolidColorBrush TickLabelBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x8F)));

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(SettingSliderControl), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
        nameof(Description), typeof(string), typeof(SettingSliderControl), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty ValueDisplayProperty = DependencyProperty.Register(
        nameof(ValueDisplay), typeof(string), typeof(SettingSliderControl), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(double), typeof(SettingSliderControl), new PropertyMetadata(0.0));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(SettingSliderControl), new PropertyMetadata(100.0));

    public static readonly DependencyProperty TickFrequencyProperty = DependencyProperty.Register(
        nameof(TickFrequency), typeof(double), typeof(SettingSliderControl), new PropertyMetadata(1.0));

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value),
        typeof(double),
        typeof(SettingSliderControl),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty TickLabelsProperty = DependencyProperty.Register(
        nameof(TickLabels),
        typeof(string),
        typeof(SettingSliderControl),
        new PropertyMetadata(string.Empty, OnTickLabelsChanged));

    public SettingSliderControl()
    {
        InitializeComponent();
        TickMarksCanvas.SizeChanged += (_, _) => RebuildTicks();
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public string ValueDisplay
    {
        get => (string)GetValue(ValueDisplayProperty);
        set => SetValue(ValueDisplayProperty, value);
    }

    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public double TickFrequency
    {
        get => (double)GetValue(TickFrequencyProperty);
        set => SetValue(TickFrequencyProperty, value);
    }

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public string TickLabels
    {
        get => (string)GetValue(TickLabelsProperty);
        set => SetValue(TickLabelsProperty, value);
    }

    private static void OnTickLabelsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SettingSliderControl control)
        {
            control.RebuildTicks();
        }
    }

    private void RebuildTicks()
    {
        TickLabelsCanvas.Children.Clear();
        TickMarksCanvas.Children.Clear();

        if (string.IsNullOrWhiteSpace(TickLabels))
        {
            TickLabelsCanvas.Visibility = Visibility.Collapsed;
            return;
        }

        var parts = TickLabels.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            TickLabelsCanvas.Visibility = Visibility.Collapsed;
            return;
        }

        TickLabelsCanvas.Visibility = Visibility.Visible;

        double width = TickMarksCanvas.ActualWidth;
        if (width <= 8)
        {
            return;
        }

        // Exact thumb radius (15px thumb => 7.5px center inset on each end) so ticks & labels match thumb stops pixel-for-pixel.
        const double thumbHalf = 7.5;
        double usable = Math.Max(0.0, width - (thumbHalf * 2.0));
        int intervals = parts.Length - 1;

        for (int i = 0; i < parts.Length; i++)
        {
            double x = thumbHalf + (usable * i / intervals);

            var tick = new Rectangle
            {
                Width = 1.5,
                Height = 14,
                Fill = TickLineBrush,
                RadiusX = 0.75,
                RadiusY = 0.75
            };
            Canvas.SetLeft(tick, x - 0.75);
            Canvas.SetTop(tick, 5);
            TickMarksCanvas.Children.Add(tick);

            var tb = new TextBlock
            {
                Text = parts[i],
                Foreground = TickLabelBrush,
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
            TickLabelsCanvas.Children.Add(tb);
        }
    }

    private static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }
}
