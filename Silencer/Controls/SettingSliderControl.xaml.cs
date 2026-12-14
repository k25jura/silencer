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

    /// <summary>
    /// Comma-separated tick labels rendered evenly along the slider, e.g. "-60,-45,-30,-15,0".
    /// </summary>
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
        TickLabelsGrid.Children.Clear();
        TickLabelsGrid.ColumnDefinitions.Clear();
        TickMarksCanvas.Children.Clear();

        if (string.IsNullOrWhiteSpace(TickLabels))
        {
            TickLabelsGrid.Visibility = Visibility.Collapsed;
            return;
        }

        var parts = TickLabels.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            TickLabelsGrid.Visibility = Visibility.Collapsed;
            return;
        }

        TickLabelsGrid.Visibility = Visibility.Visible;

        // Place labels evenly using proportional spacing matching thumb center travel (7px inset on each end).
        double width = TickMarksCanvas.ActualWidth;
        const double thumbHalf = 7.0;
        double usable = Math.Max(0, width - (thumbHalf * 2));

        // Labels row (Grid with equal columns for crisp left/center/right alignment)
        int intervals = parts.Length - 1;
        for (int i = 0; i < intervals; i++)
        {
            TickLabelsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        for (int i = 0; i < parts.Length; i++)
        {
            var tb = new TextBlock
            {
                Text = parts[i],
                Foreground = TickLabelBrush,
                FontSize = 10.5
            };
            System.Windows.Documents.Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);

            if (i == 0)
            {
                Grid.SetColumn(tb, 0);
                tb.HorizontalAlignment = HorizontalAlignment.Left;
            }
            else if (i == parts.Length - 1)
            {
                Grid.SetColumn(tb, intervals - 1);
                tb.HorizontalAlignment = HorizontalAlignment.Right;
            }
            else
            {
                Grid.SetColumn(tb, i - 1);
                Grid.SetColumnSpan(tb, 2);
                tb.HorizontalAlignment = HorizontalAlignment.Center;
            }

            TickLabelsGrid.Children.Add(tb);

            if (usable > 4)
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
            }
        }
    }

    private static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }
}
