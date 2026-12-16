using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Silencer.Models;

namespace Silencer.Controls;

public partial class PositionPickerControl : UserControl
{
    private static readonly SolidColorBrush SelectedBgBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x28, 0x28, 0x30)));
    private static readonly SolidColorBrush SelectedBorderBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xED, 0xED, 0xED)));
    private static readonly SolidColorBrush SelectedPillBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xED, 0xED, 0xED)));

    public static readonly DependencyProperty SelectedPositionProperty = DependencyProperty.Register(
        nameof(SelectedPosition),
        typeof(OverlayPosition),
        typeof(PositionPickerControl),
        new FrameworkPropertyMetadata(
            OverlayPosition.TopCenter,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            OnSelectedPositionChanged));

    private readonly Button[] _tiles;

    public PositionPickerControl()
    {
        InitializeComponent();
        _tiles =
        [
            TileTopLeft, TileTopCenter, TileTopRight,
            TileMiddleLeft, TileCenter, TileMiddleRight,
            TileBottomLeft, TileBottomCenter, TileBottomRight
        ];
        UpdateSelectionVisuals();
    }

    public OverlayPosition SelectedPosition
    {
        get => (OverlayPosition)GetValue(SelectedPositionProperty);
        set => SetValue(SelectedPositionProperty, value);
    }

    private static void OnSelectedPositionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PositionPickerControl picker)
        {
            picker.UpdateSelectionVisuals();
        }
    }

    private void OnTileClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: OverlayPosition pos })
        {
            SelectedPosition = pos;
        }
    }

    private void UpdateSelectionVisuals()
    {
        foreach (var tile in _tiles)
        {
            bool isSelected = tile.Tag is OverlayPosition pos && pos == SelectedPosition;
            if (isSelected)
            {
                tile.Background = SelectedBgBrush;
                tile.BorderBrush = SelectedBorderBrush;
                tile.BorderThickness = new Thickness(1.25);
                tile.Foreground = SelectedPillBrush;
            }
            else
            {
                tile.ClearValue(BackgroundProperty);
                tile.ClearValue(BorderBrushProperty);
                tile.ClearValue(BorderThicknessProperty);
                tile.ClearValue(ForegroundProperty);
            }
        }
    }

    private static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }
}
