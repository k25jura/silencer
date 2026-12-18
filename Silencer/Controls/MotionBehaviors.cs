using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Silencer.Services;

namespace Silencer.Controls;

/// <summary>
/// Lightweight attached WPF animation behaviors that respect <see cref="UiMotion.IsEnabled"/>.
/// </summary>
public static class MotionBehaviors
{
    private static readonly Color TrackOffBg = Color.FromRgb(0x2A, 0x2A, 0x2E);
    private static readonly Color TrackOffBorder = Color.FromRgb(0x3B, 0x3B, 0x40);
    private static readonly Color TrackOnColor = Color.FromRgb(0xED, 0xED, 0xED);
    private static readonly Color KnobOffColor = Color.FromRgb(0x9A, 0x9A, 0xA0);
    private static readonly Color KnobOnColor = Color.FromRgb(0x10, 0x10, 0x10);

    private const double ToggleTravelX = 17.0;

    // --- 1. Animated Toggle Switch (travel + smear stretch + color fade) ---

    public static readonly DependencyProperty EnableToggleMotionProperty = DependencyProperty.RegisterAttached(
        "EnableToggleMotion",
        typeof(bool),
        typeof(MotionBehaviors),
        new PropertyMetadata(false, OnEnableToggleMotionChanged));

    public static bool GetEnableToggleMotion(DependencyObject obj) => (bool)obj.GetValue(EnableToggleMotionProperty);
    public static void SetEnableToggleMotion(DependencyObject obj, bool value) => obj.SetValue(EnableToggleMotionProperty, value);

    private static void OnEnableToggleMotionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not CheckBox cb)
        {
            return;
        }

        if ((bool)e.NewValue)
        {
            cb.Loaded += OnToggleLoaded;
            cb.Checked += OnToggleCheckedChanged;
            cb.Unchecked += OnToggleCheckedChanged;
            cb.IsEnabledChanged += OnToggleEnabledChanged;
        }
        else
        {
            cb.Loaded -= OnToggleLoaded;
            cb.Checked -= OnToggleCheckedChanged;
            cb.Unchecked -= OnToggleCheckedChanged;
            cb.IsEnabledChanged -= OnToggleEnabledChanged;
        }
    }

    private static void OnToggleLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox cb)
        {
            ApplyToggleVisual(cb, animate: false);
            ApplyEnabledOpacity(cb, cb.IsEnabled, animate: false);
        }
    }

    private static void OnToggleCheckedChanged(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox cb)
        {
            ApplyToggleVisual(cb, animate: cb.IsLoaded && UiMotion.IsEnabled);
        }
    }

    private static void OnToggleEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is CheckBox cb)
        {
            ApplyEnabledOpacity(cb, cb.IsEnabled, animate: cb.IsLoaded && UiMotion.IsEnabled);
        }
    }

    private static void ApplyToggleVisual(CheckBox cb, bool animate)
    {
        if (cb.Template?.FindName("Track", cb) is not Border track ||
            cb.Template?.FindName("Knob", cb) is not Border knob)
        {
            return;
        }

        bool isOn = cb.IsChecked == true;
        double targetX = isOn ? ToggleTravelX : 0.0;
        Color targetTrackBg = isOn ? TrackOnColor : TrackOffBg;
        Color targetTrackBorder = isOn ? TrackOnColor : TrackOffBorder;
        Color targetKnobBg = isOn ? KnobOnColor : KnobOffColor;

        var trackBgBrush = EnsureMutableBrush(track.Background, targetTrackBg);
        track.Background = trackBgBrush;
        var trackBorderBrush = EnsureMutableBrush(track.BorderBrush, targetTrackBorder);
        track.BorderBrush = trackBorderBrush;
        var knobBrush = EnsureMutableBrush(knob.Background, targetKnobBg);
        knob.Background = knobBrush;

        EnsureKnobTransforms(knob, out var scale, out var translate);

        if (!animate)
        {
            translate.BeginAnimation(TranslateTransform.XProperty, null);
            translate.X = targetX;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            scale.ScaleX = 1.0;
            scale.ScaleY = 1.0;

            trackBgBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            trackBgBrush.Color = targetTrackBg;
            trackBorderBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            trackBorderBrush.Color = targetTrackBorder;
            knobBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            knobBrush.Color = targetKnobBg;
            return;
        }

        var moveDuration = TimeSpan.FromMilliseconds(200);
        var colorDuration = TimeSpan.FromMilliseconds(180);

        var moveAnim = new DoubleAnimation
        {
            To = targetX,
            Duration = moveDuration,
            EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
        };
        translate.BeginAnimation(TranslateTransform.XProperty, moveAnim);

        // Subtle horizontal smear/squash during travel (1.0 -> 1.28 -> 1.0)
        var smearX = new DoubleAnimationUsingKeyFrames();
        smearX.KeyFrames.Add(new EasingDoubleKeyFrame(1.28, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(65)),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        smearX.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(moveDuration),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, smearX);

        var smearY = new DoubleAnimationUsingKeyFrames();
        smearY.KeyFrames.Add(new EasingDoubleKeyFrame(0.90, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(65)),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        smearY.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(moveDuration),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, smearY);

        var colorEase = new CubicEase { EasingMode = EasingMode.EaseOut };
        trackBgBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(targetTrackBg, colorDuration) { EasingFunction = colorEase });
        trackBorderBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(targetTrackBorder, colorDuration) { EasingFunction = colorEase });
        knobBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(targetKnobBg, colorDuration) { EasingFunction = colorEase });
    }

    private static void EnsureKnobTransforms(Border knob, out ScaleTransform scale, out TranslateTransform translate)
    {
        if (knob.RenderTransform is TransformGroup group &&
            group.Children.Count >= 2 &&
            group.Children[0] is ScaleTransform existingScale &&
            group.Children[1] is TranslateTransform existingTranslate)
        {
            scale = existingScale;
            translate = existingTranslate;
            return;
        }

        scale = new ScaleTransform(1.0, 1.0);
        translate = new TranslateTransform(0.0, 0.0);
        var tg = new TransformGroup();
        tg.Children.Add(scale);
        tg.Children.Add(translate);
        knob.RenderTransformOrigin = new Point(0.5, 0.5);
        knob.RenderTransform = tg;
    }

    private static SolidColorBrush EnsureMutableBrush(Brush? current, Color fallback)
    {
        if (current is SolidColorBrush scb)
        {
            return scb.IsFrozen ? new SolidColorBrush(scb.Color) : scb;
        }

        return new SolidColorBrush(fallback);
    }

    // --- 2. Smooth Slider Thumb Scale (hover & drag) ---

    public static readonly DependencyProperty EnableThumbScaleProperty = DependencyProperty.RegisterAttached(
        "EnableThumbScale",
        typeof(bool),
        typeof(MotionBehaviors),
        new PropertyMetadata(false, OnEnableThumbScaleChanged));

    public static bool GetEnableThumbScale(DependencyObject obj) => (bool)obj.GetValue(EnableThumbScaleProperty);
    public static void SetEnableThumbScale(DependencyObject obj, bool value) => obj.SetValue(EnableThumbScaleProperty, value);

    private static void OnEnableThumbScaleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Thumb thumb)
        {
            return;
        }

        if ((bool)e.NewValue)
        {
            thumb.MouseEnter += OnThumbStateChanged;
            thumb.MouseLeave += OnThumbStateChanged;
            thumb.DragStarted += OnThumbDragStarted;
            thumb.DragCompleted += OnThumbDragCompleted;
        }
        else
        {
            thumb.MouseEnter -= OnThumbStateChanged;
            thumb.MouseLeave -= OnThumbStateChanged;
            thumb.DragStarted -= OnThumbDragStarted;
            thumb.DragCompleted -= OnThumbDragCompleted;
        }
    }

    private static void OnThumbStateChanged(object sender, MouseEventArgs e)
    {
        if (sender is Thumb thumb)
        {
            AnimateThumbScale(thumb);
        }
    }

    private static void OnThumbDragStarted(object sender, DragStartedEventArgs e)
    {
        if (sender is Thumb thumb)
        {
            AnimateThumbScale(thumb);
        }
    }

    private static void OnThumbDragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (sender is Thumb thumb)
        {
            AnimateThumbScale(thumb);
        }
    }

    private static void AnimateThumbScale(Thumb thumb)
    {
        if (thumb.Template?.FindName("ThumbCircle", thumb) is not FrameworkElement circle)
        {
            return;
        }

        if (circle.RenderTransform is not ScaleTransform st || st.IsFrozen)
        {
            st = new ScaleTransform(1.0, 1.0);
            circle.RenderTransformOrigin = new Point(0.5, 0.5);
            circle.RenderTransform = st;
        }

        double target = thumb.IsDragging ? 1.22 : thumb.IsMouseOver ? 1.12 : 1.0;

        if (!UiMotion.IsEnabled)
        {
            st.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            st.ScaleX = target;
            st.ScaleY = target;
            return;
        }

        var anim = new DoubleAnimation
        {
            To = target,
            Duration = TimeSpan.FromMilliseconds(140),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        st.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
    }

    // --- 3. Enabled / Disabled Opacity Fade ---

    public static readonly DependencyProperty EnableDisabledFadeProperty = DependencyProperty.RegisterAttached(
        "EnableDisabledFade",
        typeof(bool),
        typeof(MotionBehaviors),
        new PropertyMetadata(false, OnEnableDisabledFadeChanged));

    public static bool GetEnableDisabledFade(DependencyObject obj) => (bool)obj.GetValue(EnableDisabledFadeProperty);
    public static void SetEnableDisabledFade(DependencyObject obj, bool value) => obj.SetValue(EnableDisabledFadeProperty, value);

    private static void OnEnableDisabledFadeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe)
        {
            return;
        }

        if ((bool)e.NewValue)
        {
            fe.Loaded += OnDisabledFadeLoaded;
            fe.IsEnabledChanged += OnDisabledFadeEnabledChanged;
        }
        else
        {
            fe.Loaded -= OnDisabledFadeLoaded;
            fe.IsEnabledChanged -= OnDisabledFadeEnabledChanged;
        }
    }

    private static void OnDisabledFadeLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe)
        {
            ApplyEnabledOpacity(fe, fe.IsEnabled, animate: false);
        }
    }

    private static void OnDisabledFadeEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is FrameworkElement fe)
        {
            ApplyEnabledOpacity(fe, fe.IsEnabled, animate: fe.IsLoaded && UiMotion.IsEnabled);
        }
    }

    private static void ApplyEnabledOpacity(UIElement element, bool isEnabled, bool animate)
    {
        // Never compound opacity when a visual/logical ancestor with EnableDisabledFade is already disabled
        bool ancestorAlreadyDimmed = !isEnabled && HasDisabledFadeAncestor(element);
        double target = (isEnabled || ancestorAlreadyDimmed) ? 1.0 : 0.45;
        if (!animate)
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = target;
            return;
        }

        var anim = new DoubleAnimation
        {
            To = target,
            Duration = TimeSpan.FromMilliseconds(160),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        element.BeginAnimation(UIElement.OpacityProperty, anim);
    }

    private static bool HasDisabledFadeAncestor(DependencyObject child)
    {
        DependencyObject? current = VisualTreeHelper.GetParent(child) ?? LogicalTreeHelper.GetParent(child);
        while (current is not null)
        {
            if (current is UIElement parentUi &&
                !parentUi.IsEnabled &&
                (GetEnableDisabledFade(current) || GetEnableToggleMotion(current)))
            {
                return true;
            }

            current = VisualTreeHelper.GetParent(current) ?? LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

    // --- 4. Swatch Hover Scale & Active Ring Fade ---

    public static readonly DependencyProperty EnableSwatchMotionProperty = DependencyProperty.RegisterAttached(
        "EnableSwatchMotion",
        typeof(bool),
        typeof(MotionBehaviors),
        new PropertyMetadata(false, OnEnableSwatchMotionChanged));

    public static bool GetEnableSwatchMotion(DependencyObject obj) => (bool)obj.GetValue(EnableSwatchMotionProperty);
    public static void SetEnableSwatchMotion(DependencyObject obj, bool value) => obj.SetValue(EnableSwatchMotionProperty, value);

    public static readonly DependencyProperty IsSwatchActiveProperty = DependencyProperty.RegisterAttached(
        "IsSwatchActive",
        typeof(bool),
        typeof(MotionBehaviors),
        new PropertyMetadata(false, OnIsSwatchActiveChanged));

    public static bool GetIsSwatchActive(DependencyObject obj) => (bool)obj.GetValue(IsSwatchActiveProperty);
    public static void SetIsSwatchActive(DependencyObject obj, bool value) => obj.SetValue(IsSwatchActiveProperty, value);

    private static void OnEnableSwatchMotionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Button btn)
        {
            return;
        }

        if ((bool)e.NewValue)
        {
            btn.Loaded += OnSwatchLoaded;
            btn.MouseEnter += OnSwatchHoverChanged;
            btn.MouseLeave += OnSwatchHoverChanged;
        }
        else
        {
            btn.Loaded -= OnSwatchLoaded;
            btn.MouseEnter -= OnSwatchHoverChanged;
            btn.MouseLeave -= OnSwatchHoverChanged;
        }
    }

    private static void OnSwatchLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn)
        {
            ApplySwatchState(btn, animate: false);
        }
    }

    private static void OnSwatchHoverChanged(object sender, MouseEventArgs e)
    {
        if (sender is Button btn)
        {
            ApplySwatchState(btn, animate: btn.IsLoaded && UiMotion.IsEnabled);
        }
    }

    private static void OnIsSwatchActiveChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Button btn)
        {
            ApplySwatchState(btn, animate: btn.IsLoaded && UiMotion.IsEnabled);
        }
    }

    private static void ApplySwatchState(Button btn, bool animate)
    {
        bool active = GetIsSwatchActive(btn);
        bool hovered = btn.IsMouseOver;

        if (btn.Template?.FindName("SwatchRoot", btn) is FrameworkElement root)
        {
            if (root.RenderTransform is not ScaleTransform st || st.IsFrozen)
            {
                st = new ScaleTransform(1.0, 1.0);
                root.RenderTransformOrigin = new Point(0.5, 0.5);
                root.RenderTransform = st;
            }

            double targetScale = hovered ? 1.12 : active ? 1.04 : 1.0;
            if (animate)
            {
                var scaleAnim = new DoubleAnimation
                {
                    To = targetScale,
                    Duration = TimeSpan.FromMilliseconds(150),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                st.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
                st.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
            }
            else
            {
                st.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                st.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                st.ScaleX = targetScale;
                st.ScaleY = targetScale;
            }
        }

        if (btn.Template?.FindName("ActiveRing", btn) is UIElement ring)
        {
            double targetOpacity = active ? 1.0 : hovered ? 0.35 : 0.0;
            if (animate)
            {
                ring.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation
                {
                    To = targetOpacity,
                    Duration = TimeSpan.FromMilliseconds(170),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
            }
            else
            {
                ring.BeginAnimation(UIElement.OpacityProperty, null);
                ring.Opacity = targetOpacity;
            }
        }
    }

    // --- 5. Smooth Chevron Rotation (0 <-> 180 deg) ---

    public static readonly DependencyProperty ChevronExpandedProperty = DependencyProperty.RegisterAttached(
        "ChevronExpanded",
        typeof(bool),
        typeof(MotionBehaviors),
        new PropertyMetadata(false, OnChevronExpandedChanged));

    public static bool GetChevronExpanded(DependencyObject obj) => (bool)obj.GetValue(ChevronExpandedProperty);
    public static void SetChevronExpanded(DependencyObject obj, bool value) => obj.SetValue(ChevronExpandedProperty, value);

    private static void OnChevronExpandedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe)
        {
            return;
        }

        bool expanded = (bool)e.NewValue;
        double targetAngle = expanded ? 180.0 : 0.0;

        if (fe.RenderTransform is not RotateTransform rt || rt.IsFrozen)
        {
            rt = new RotateTransform(0.0);
            fe.RenderTransformOrigin = new Point(0.5, 0.5);
            fe.RenderTransform = rt;
        }

        if (!fe.IsLoaded || !UiMotion.IsEnabled)
        {
            rt.BeginAnimation(RotateTransform.AngleProperty, null);
            rt.Angle = targetAngle;
            return;
        }

        rt.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation
        {
            To = targetAngle,
            Duration = TimeSpan.FromMilliseconds(190),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }
}
