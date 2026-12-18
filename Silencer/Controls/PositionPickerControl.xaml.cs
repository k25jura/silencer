using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Silencer.Models;
using Silencer.Services;

namespace Silencer.Controls;

public partial class PositionPickerControl : UserControl
{
    private static readonly Color DefaultBgColor = Color.FromRgb(0x16, 0x16, 0x1A);
    private static readonly Color HoverBgColor = Color.FromRgb(0x21, 0x21, 0x27);
    private static readonly Color SelectedBgColor = Color.FromRgb(0x2B, 0x2B, 0x34);
    private static readonly Color DefaultBorderColor = Color.FromRgb(0x25, 0x25, 0x2B);
    private static readonly Color HoverBorderColor = Color.FromRgb(0x4E, 0x4E, 0x5A);
    private static readonly Color SelectedBorderColor = Color.FromRgb(0xED, 0xED, 0xED);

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

        foreach (var tile in _tiles)
        {
            tile.Background = new SolidColorBrush(DefaultBgColor);
            tile.BorderBrush = new SolidColorBrush(DefaultBorderColor);
            tile.MouseEnter += OnTileHoverChanged;
            tile.MouseLeave += OnTileHoverChanged;
        }

        Loaded += (_, _) => UpdateSelectionVisuals(animate: false);
        UpdateSelectionVisuals(animate: false);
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
            picker.UpdateSelectionVisuals(animate: picker.IsLoaded && UiMotion.IsEnabled);
        }
    }

    private void OnTileClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: OverlayPosition pos })
        {
            SelectedPosition = pos;
        }
    }

    private void OnTileHoverChanged(object sender, MouseEventArgs e)
    {
        if (sender is Button tile)
        {
            ApplyTileVisual(tile, animate: IsLoaded && UiMotion.IsEnabled);
        }
    }

    private void UpdateSelectionVisuals(bool animate)
    {
        foreach (var tile in _tiles)
        {
            ApplyTileVisual(tile, animate);
        }
    }

    private void ApplyTileVisual(Button tile, bool animate)
    {
        bool isSelected = tile.Tag is OverlayPosition pos && pos == SelectedPosition;
        bool isHovered = tile.IsMouseOver;

        Color targetBg = isSelected ? SelectedBgColor : isHovered ? HoverBgColor : DefaultBgColor;
        Color targetBorder = isSelected ? SelectedBorderColor : isHovered ? HoverBorderColor : DefaultBorderColor;
        tile.BorderThickness = isSelected ? new Thickness(1.5) : new Thickness(1.0);

        if (tile.Background is not SolidColorBrush bgBrush || bgBrush.IsFrozen)
        {
            bgBrush = new SolidColorBrush(DefaultBgColor);
            tile.Background = bgBrush;
        }

        if (tile.BorderBrush is not SolidColorBrush borderBrush || borderBrush.IsFrozen)
        {
            borderBrush = new SolidColorBrush(DefaultBorderColor);
            tile.BorderBrush = borderBrush;
        }

        if (animate)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(160);
            bgBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(targetBg, dur) { EasingFunction = ease });
            borderBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(targetBorder, dur) { EasingFunction = ease });
        }
        else
        {
            bgBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            bgBrush.Color = targetBg;
            borderBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            borderBrush.Color = targetBorder;
        }

        if (tile.Template?.FindName("TileBorder", tile) is FrameworkElement borderEl)
        {
            if (borderEl.RenderTransform is not ScaleTransform st || st.IsFrozen)
            {
                st = new ScaleTransform(1.0, 1.0);
                borderEl.RenderTransformOrigin = new Point(0.5, 0.5);
                borderEl.RenderTransform = st;
            }

            double targetScale = isHovered ? 1.03 : 1.0;
            if (animate)
            {
                var anim = new DoubleAnimation(targetScale, TimeSpan.FromMilliseconds(130))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                st.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
                st.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
            }
            else
            {
                st.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                st.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                st.ScaleX = targetScale;
                st.ScaleY = targetScale;
            }
        }
    }
}
